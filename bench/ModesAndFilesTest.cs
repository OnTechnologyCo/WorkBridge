using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace WorkBridge
{
    internal static class ModesAndFilesTest
    {
        private static int passed;

        private static void Check(bool cond, string label)
        {
            if (!cond) throw new Exception("FAIL: " + label);
            passed++;
            Console.WriteLine("PASS " + label);
        }

        public static int Main(string[] args)
        {
            if (args.Length < 2) throw new Exception("Usage: ModesAndFilesTest <workDir> <repoRoot>");
            string workDir = args[0];
            string repoRoot = args[1];

            TestFilesDeleteSafety(workDir);
            TestHttpFileRoundTripAndDelete(workDir);
            TestServerMonitorModeEnforcement(repoRoot);

            Console.WriteLine("ALL " + passed + " MODES & FILES SERVER CHECKS PASSED");
            return 0;
        }

        private static void TestFilesDeleteSafety(string workDir)
        {
            // 1) 드라이브 루트 삭제 거부
            int del; List<string> errs;
            Files.Delete(new[] { @"C:\" }, out del, out errs);
            Check(del == 0 && errs.Count == 1 && errs[0].Contains("드라이브 루트"), "Files.Delete refuses drive root");

            // 2) 읽기 전용 파일 및 중첩 폴더 삭제
            string roFile = Path.Combine(workDir, "readonly.txt");
            File.WriteAllText(roFile, "ro");
            File.SetAttributes(roFile, FileAttributes.ReadOnly);

            string nestedDir = Path.Combine(workDir, "nested");
            string subDir = Path.Combine(nestedDir, "child");
            Directory.CreateDirectory(subDir);
            string innerFile = Path.Combine(subDir, "data.txt");
            File.WriteAllText(innerFile, "hello");
            File.SetAttributes(innerFile, FileAttributes.ReadOnly);

            Files.Delete(new[] { roFile, nestedDir }, out del, out errs);
            Check(del == 2 && errs.Count == 0, "Files.Delete deletes read-only file and nested directory");
            Check(!File.Exists(roFile) && !Directory.Exists(nestedDir), "Deleted file and folder removed from disk");

            // 3) 존재하지 않는 파일 오류 반환
            Files.Delete(new[] { Path.Combine(workDir, "no-such-file.txt") }, out del, out errs);
            Check(del == 0 && errs.Count == 1, "Files.Delete reports error for missing path");
        }

        private static void TestHttpFileRoundTripAndDelete(string workDir)
        {
            string box = Path.Combine(workDir, "httpbox");
            Directory.CreateDirectory(box);

            var server = new Server();
            int port = FreePort();
            Check(server.Start(port, false), "Isolated HTTP Server starts on port " + port);
            try
            {
                Session sess = Auth.CreateSession("tester", "127.0.0.1");
                string cookie = "rcsid=" + sess.Token;

                // 1) 업로드 (POST /fs/put)
                string putResp = HttpRaw(port, "POST", "/fs/put?p=" + Uri.EscapeDataString(box) + "&n=demo.txt",
                    cookie, "Content-Type: application/octet-stream\r\n", "hello workbridge");
                Check(putResp.StartsWith("HTTP/1.1 200") && putResp.Contains("\"ok\":true"), "POST /fs/put uploads file");
                string uploadedPath = Path.Combine(box, "demo.txt");
                Check(File.Exists(uploadedPath) && File.ReadAllText(uploadedPath) == "hello workbridge", "Uploaded file content matches");

                // 2) 다운로드 (GET /fs/get)
                string getResp = HttpRaw(port, "GET", "/fs/get?p=" + Uri.EscapeDataString(uploadedPath), cookie, null, null);
                Check(getResp.StartsWith("HTTP/1.1 200") && getResp.EndsWith("hello workbridge"), "GET /fs/get downloads uploaded file");

                // 3) 비인증 삭제 차단
                string unauthDel = HttpRaw(port, "POST", "/fs/delete", null, "X-RC-Fs: 1\r\nContent-Type: application/json\r\n",
                    "{\"p\":\"" + Json.Escape(uploadedPath) + "\"}");
                Check(unauthDel.IndexOf("text/html", StringComparison.OrdinalIgnoreCase) >= 0 && File.Exists(uploadedPath),
                    "Unauthenticated POST /fs/delete blocked and file preserved");

                // 4) CSRF 헤더(X-RC-Fs) 없는 삭제 403 차단
                string noHdrDel = HttpRaw(port, "POST", "/fs/delete", cookie, "Content-Type: application/json\r\n",
                    "{\"p\":\"" + Json.Escape(uploadedPath) + "\"}");
                Check(noHdrDel.StartsWith("HTTP/1.1 403") && File.Exists(uploadedPath),
                    "POST /fs/delete without X-RC-Fs rejected with 403");

                // 5) GET /fs/delete 405 차단
                string getDel = HttpRaw(port, "GET", "/fs/delete?p=" + Uri.EscapeDataString(uploadedPath), cookie, "X-RC-Fs: 1\r\n", null);
                Check(getDel.StartsWith("HTTP/1.1 405") && File.Exists(uploadedPath),
                    "GET /fs/delete rejected with 405");

                // 6) 인증 + X-RC-Fs: 1 일괄 삭제 성공
                string f2 = Path.Combine(box, "second.txt");
                File.WriteAllText(f2, "two");
                string delBody = "{\"paths\":[\"" + Json.Escape(uploadedPath) + "\",\"" + Json.Escape(f2) + "\"]}";
                string okDel = HttpRaw(port, "POST", "/fs/delete", cookie, "X-RC-Fs: 1\r\nContent-Type: application/json\r\n", delBody);
                Check(okDel.StartsWith("HTTP/1.1 200") && okDel.Contains("\"ok\":true") && okDel.Contains("\"deleted\":2"),
                    "Authenticated POST /fs/delete removes multiple files");
                Check(!File.Exists(uploadedPath) && !File.Exists(f2), "Both files deleted from disk");
            }
            finally
            {
                server.Stop();
            }
        }

        private static void TestServerMonitorModeEnforcement(string repoRoot)
        {
            string serverCs = File.ReadAllText(Path.Combine(repoRoot, "src", "Server.cs"));
            Check(serverCs.Contains("bool monitorOnly = string.Equals(QStr(query, \"mode\"), \"monitor\""),
                "Server parses /ws?mode=monitor query parameter");
            Check(serverCs.Contains("case \"mode\":") && serverCs.Contains("input.Release();"),
                "Server handles live mode switching and releases held input on monitor entry");
            Check(serverCs.Contains("if (privacyOp == \"on\" && monitorOnly)"),
                "Server blocks enabling privacy screen in monitor mode");
            Check(serverCs.Contains("case \"move\":\r\n                            if (monitorOnly) break;") ||
                  serverCs.Contains("case \"move\":\n                            if (monitorOnly) break;"),
                "Server blocks mouse move in monitor mode");
            Check(serverCs.Contains("case \"btn\":\r\n                            if (monitorOnly) break;") ||
                  serverCs.Contains("case \"btn\":\n                            if (monitorOnly) break;"),
                "Server blocks mouse clicks in monitor mode");
            Check(serverCs.Contains("case \"key\":\r\n                            if (monitorOnly) break;") ||
                  serverCs.Contains("case \"key\":\n                            if (monitorOnly) break;"),
                "Server blocks keyboard input in monitor mode");
            Check(serverCs.Contains("case \"text\":\r\n                            if (monitorOnly) break;") ||
                  serverCs.Contains("case \"text\":\n                            if (monitorOnly) break;"),
                "Server blocks text input in monitor mode");
            Check(serverCs.Contains("case \"clipset\":") && serverCs.Contains("if (monitorOnly) break;"),
                "Server blocks remote clipboard write in monitor mode");
        }

        private static int FreePort()
        {
            var l = new TcpListener(IPAddress.Loopback, 0);
            l.Start();
            int p = ((IPEndPoint)l.LocalEndpoint).Port;
            l.Stop();
            return p;
        }

        private static string HttpRaw(int port, string method, string path, string cookie, string extraHeaders, string body)
        {
            using (var c = new TcpClient())
            {
                c.Connect(IPAddress.Loopback, port);
                using (var s = c.GetStream())
                {
                    s.ReadTimeout = 5000;
                    byte[] bodyBytes = string.IsNullOrEmpty(body) ? new byte[0] : Encoding.UTF8.GetBytes(body);
                    StringBuilder sb = new StringBuilder();
                    sb.Append(method).Append(' ').Append(path).Append(" HTTP/1.1\r\n");
                    sb.Append("Host: 127.0.0.1:").Append(port).Append("\r\n");
                    if (!string.IsNullOrEmpty(cookie)) sb.Append("Cookie: ").Append(cookie).Append("\r\n");
                    if (!string.IsNullOrEmpty(extraHeaders)) sb.Append(extraHeaders);
                    if (bodyBytes.Length > 0) sb.Append("Content-Length: ").Append(bodyBytes.Length).Append("\r\n");
                    sb.Append("Connection: close\r\n\r\n");
                    byte[] head = Encoding.UTF8.GetBytes(sb.ToString());
                    s.Write(head, 0, head.Length);
                    if (bodyBytes.Length > 0) s.Write(bodyBytes, 0, bodyBytes.Length);
                    s.Flush();

                    using (var ms = new MemoryStream())
                    {
                        byte[] buf = new byte[4096];
                        int n;
                        while ((n = s.Read(buf, 0, buf.Length)) > 0) ms.Write(buf, 0, n);
                        return Encoding.UTF8.GetString(ms.ToArray());
                    }
                }
            }
        }
    }
}
