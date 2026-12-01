using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace WorkBridge
{
    internal static class RecordingCaptureTest
    {
        private static int passed;

        private static void Check(bool cond, string label)
        {
            if (!cond) throw new Exception("FAIL: " + label);
            passed++;
            Console.WriteLine("PASS " + label);
        }

        private sealed class FakeSession : IRecordingSession
        {
            private volatile bool running = true;
            private volatile bool gracefulStopped;
            public string FileName { get; private set; }
            public string FilePath { get; private set; }
            public string Encoder { get { return "FakeEncoder"; } }
            public string AudioNote { get { return "시스템 소리 + 마이크"; } }
            public bool IsRunning { get { return running; } }
            public bool GracefulStopped { get { return gracefulStopped; } }
            public long CurrentBytes { get { return File.Exists(FilePath) ? new FileInfo(FilePath).Length : 0; } }

            public FakeSession(string name, string path, int initialBytes)
            {
                FileName = name;
                FilePath = path;
                byte[] buf = new byte[initialBytes];
                for (int i = 0; i < buf.Length; i++) buf[i] = (byte)(i & 0xFF);
                File.WriteAllBytes(path, buf);
            }

            public void SimulateCrash() { running = false; }

            public void StopGracefully()
            {
                gracefulStopped = true;
                running = false;
                if (File.Exists(FilePath))
                {
                    using (var fs = new FileStream(FilePath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
                        fs.Write(new byte[] { 1, 2, 3, 4 }, 0, 4);
                }
            }

            public void Dispose() { running = false; }
        }

        private static byte[] TinyPng(byte marker)
        {
            // 유효한 PNG 시그니처 + 구별용 마커 바이트
            return new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, marker, (byte)(marker + 1), 0x00, 0x01 };
        }

        public static int Main(string[] args)
        {
            if (args.Length < 1) throw new Exception("Usage: RecordingCaptureTest <workDir> [ffmpegPath]");
            string workDir = args[0];
            string ffmpegPath = args.Length >= 2 ? args[1] : "";

            MediaStore.RootOverride = Path.Combine(workDir, "media");
            MediaStore.MinFreeDiskBytes = 1024; // 테스트 머신 디스크 여유와 무관하게 결정적 동작
            MediaStore.ResetCache();

            TestSettingsAndPathSafety();
            TestCaptureFifoAndRing();
            TestRecordingQuotaAndRecovery();
            TestRecorderLifecycle();
            TestHttpApiAndSecurity();
            if (!string.IsNullOrEmpty(ffmpegPath) && File.Exists(ffmpegPath))
                TestRealFfmpegCrashResilience(workDir, ffmpegPath);

            Console.WriteLine("ALL " + passed + " RECORDING/CAPTURE CHECKS PASSED");
            return 0;
        }

        private static void TestSettingsAndPathSafety()
        {
            var s = new MediaSettings
            {
                RecordDurationMinutes = 99999,
                RecordContinuous = true,
                RecordSystemAudio = true,
                RecordMicrophone = true,
                RecordFps = 99,
                RecordQuality = "invalid",
                RecordMaxStorageMB = 10,
                RecordOverflowPolicy = "weird",
                CaptureMaxCount = 0,
                CapturePolicy = "ring",
                CaptureFormat = "jpg"
            };
            MediaSettings saved = MediaStore.SaveSettings(s);
            Check(saved.RecordDurationMinutes == 1440, "duration clamped to max 1440 min");
            Check(saved.RecordFps == 15, "invalid fps normalized to 15");
            Check(saved.RecordQuality == "medium", "invalid quality normalized to medium");
            Check(saved.RecordMaxStorageMB == 50, "min storage clamped to 50 MB");
            Check(saved.RecordOverflowPolicy == "ring", "invalid overflow policy normalized to ring");
            Check(saved.CaptureMaxCount == 1, "min capture count clamped to 1");
            Check(saved.CapturePolicy == "ring" && saved.CaptureFormat == "jpg", "valid capture policy and format preserved");

            MediaStore.ResetCache();
            MediaSettings reloaded = MediaStore.LoadSettings();
            Check(reloaded.RecordDurationMinutes == 1440 && reloaded.RecordMicrophone && reloaded.CapturePolicy == "ring",
                "settings persisted atomically across reload");

            // 경로 이탈 / 확장자 검증
            Check(!MediaStore.IsSafeFileName("recordings", "../secret.mp4"), "rejects parent traversal in recordings");
            Check(!MediaStore.IsSafeFileName("recordings", "a\\b.mp4"), "rejects backslash in filename");
            Check(!MediaStore.IsSafeFileName("recordings", "evil.exe"), "rejects non-mp4 in recordings");
            Check(MediaStore.IsSafeFileName("recordings", "rec_20261201_101500.mp4"), "accepts valid mp4 filename");
            Check(!MediaStore.IsSafeFileName("captures", "cap_001.mp4"), "rejects mp4 in captures");
            Check(MediaStore.IsSafeFileName("captures", "cap_001.png"), "accepts png in captures");
            Check(MediaStore.ResolveMediaFile("recordings", "..\\media-settings.json") == null, "ResolveMediaFile blocks traversal");
        }

        private static void TestCaptureFifoAndRing()
        {
            // 1) FIFO 모드: 최대 3장, 5장 저장 시 오래된 2장 자동 삭제
            MediaStore.DeleteAll("captures", "");
            var s = MediaStore.LoadSettings();
            s.CaptureMaxCount = 3;
            s.CapturePolicy = "fifo";
            s.CaptureFormat = "png";
            MediaStore.SaveSettings(s);

            var createdNames = new List<string>();
            for (int i = 1; i <= 5; i++)
            {
                int count, maxCount; string policy;
                MediaFileItem item = MediaStore.SaveCapture(TinyPng((byte)i), null, out count, out maxCount, out policy);
                createdNames.Add(item.Name);
                // LastWriteTimeUtc 차이를 확실히 두기 위해 시각을 조정한다.
                File.SetLastWriteTimeUtc(MediaStore.ResolveMediaFile("captures", item.Name), DateTime.UtcNow.AddSeconds(i));
            }
            MediaStore.EnforceCaptureCount();

            var list = MediaStore.ListFiles("captures", "");
            Check(list.Count == 3, "FIFO capture retains exactly max 3 files");
            Check(MediaStore.ResolveMediaFile("captures", createdNames[0]) != null && !File.Exists(MediaStore.ResolveMediaFile("captures", createdNames[0])),
                "FIFO oldest capture #1 deleted");
            Check(!File.Exists(MediaStore.ResolveMediaFile("captures", createdNames[1])), "FIFO oldest capture #2 deleted");
            Check(File.Exists(MediaStore.ResolveMediaFile("captures", createdNames[4])), "FIFO newest capture #5 retained");

            // 2) Ring 모드: 최대 3장, 5장 저장 시 001 -> 002 -> 003 -> 001(덮어쓰기) -> 002(덮어쓰기)
            MediaStore.DeleteAll("captures", "");
            s.CaptureMaxCount = 3;
            s.CapturePolicy = "ring";
            s.CaptureFormat = "png";
            s.CaptureRingIndex = 0;
            MediaStore.SaveSettings(s);

            var ringNames = new List<string>();
            for (int i = 1; i <= 5; i++)
            {
                int count, maxCount; string policy;
                MediaFileItem item = MediaStore.SaveCapture(TinyPng((byte)(10 + i)), null, out count, out maxCount, out policy);
                ringNames.Add(item.Name);
            }
            Check(ringNames[0] == "cap_001.png" && ringNames[1] == "cap_002.png" && ringNames[2] == "cap_003.png",
                "Ring capture fills slots 001..003");
            Check(ringNames[3] == "cap_001.png" && ringNames[4] == "cap_002.png",
                "Ring capture wraps around to overwrite 001 and 002");

            byte[] slot1 = File.ReadAllBytes(MediaStore.ResolveMediaFile("captures", "cap_001.png"));
            Check(slot1[8] == 14, "Ring slot 001 contains overwritten 4th capture payload");

            // 설정 재저장 시 링 인덱스가 초기화되지 않고 이어지는지 확인
            MediaStore.SaveSettings(new MediaSettings { CaptureMaxCount = 3, CapturePolicy = "ring", CaptureFormat = "jpg" });
            int c2, m2; string p2;
            MediaFileItem sixth = MediaStore.SaveCapture(TinyPng(20), null, out c2, out m2, out p2);
            Check(sixth.Name == "cap_003.jpg", "Ring index persists across settings save and switches format cleanly");
            Check(!File.Exists(Path.Combine(MediaStore.CapturesDir, "cap_003.png")), "Old extension for overwritten ring slot removed");

            // 수량을 2로 줄이면 즉시 2장으로 정리된다.
            MediaStore.SaveSettings(new MediaSettings { CaptureMaxCount = 2, CapturePolicy = "ring", CaptureFormat = "png" });
            MediaStore.EnforceCaptureCount();
            Check(MediaStore.ListFiles("captures", "").Count == 2, "Lowering capture max count immediately trims excess captures");
        }

        private static void TestRecordingQuotaAndRecovery()
        {
            MediaStore.DeleteAll("recordings", "");
            string dir = MediaStore.RecordingsDir;

            // 비정상 종료 잔여 파일 복구 테스트: 0바이트/임시 파일은 삭제, 기록된 fMP4는 보존
            string emptyMp4 = Path.Combine(dir, "rec_20260101_000001.mp4");
            string validMp4 = Path.Combine(dir, "rec_20260101_000002.mp4");
            string tempFile = Path.Combine(dir, "rec_20260101_000003.tmp");
            File.WriteAllBytes(emptyMp4, new byte[0]);
            File.WriteAllBytes(validMp4, new byte[1024]);
            File.WriteAllBytes(tempFile, new byte[128]);
            MediaStore.RecoverUnfinished();
            Check(!File.Exists(emptyMp4) && !File.Exists(tempFile), "RecoverUnfinished cleans 0-byte and temp leftovers");
            Check(File.Exists(validMp4), "RecoverUnfinished preserves non-empty crash recording");

            // 저장 용량 한도(50 MB) 초과 시 ring 모드에서 오래된 파일 삭제 + 활성 파일 보호
            MediaStore.DeleteAll("recordings", "");
            var s = MediaStore.LoadSettings();
            s.RecordMaxStorageMB = 50;
            s.RecordOverflowPolicy = "ring";
            MediaStore.SaveSettings(s);

            string f1 = Path.Combine(dir, "rec_20260101_010000.mp4");
            string f2 = Path.Combine(dir, "rec_20260101_020000.mp4");
            string f3 = Path.Combine(dir, "rec_20260101_030000.mp4");
            CreateSparseFile(f1, 25L * 1024 * 1024, DateTime.UtcNow.AddMinutes(-30));
            CreateSparseFile(f2, 20L * 1024 * 1024, DateTime.UtcNow.AddMinutes(-20));
            CreateSparseFile(f3, 15L * 1024 * 1024, DateTime.UtcNow.AddMinutes(-10)); // 총 60 MB > 50 MB

            QuotaResult qr = MediaStore.EnforceRecordingQuota("rec_20260101_030000.mp4", 0);
            Check(qr == QuotaResult.Ok, "Ring quota succeeds by pruning oldest file");
            Check(!File.Exists(f1), "Oldest recording f1 pruned");
            Check(File.Exists(f2) && File.Exists(f3), "Newer recording f2 and active recording f3 preserved");

            // 활성 파일 삭제 금지 검증
            string delErr;
            Check(!MediaStore.DeleteFile("recordings", "rec_20260101_030000.mp4", "rec_20260101_030000.mp4", out delErr),
                "Active recording cannot be deleted");

            // stop 정책: 초과 시 파일 삭제하지 않고 LimitReached 반환
            s.RecordOverflowPolicy = "stop";
            MediaStore.SaveSettings(s);
            CreateSparseFile(f1, 25L * 1024 * 1024, DateTime.UtcNow.AddMinutes(-30)); // 다시 60 MB
            QuotaResult stopQr = MediaStore.EnforceRecordingQuota("rec_20260101_030000.mp4", 0);
            Check(stopQr == QuotaResult.LimitReached && File.Exists(f1), "Stop policy reports LimitReached without deleting oldest");

            MediaStore.DeleteAll("recordings", "");
        }

        private static void CreateSparseFile(string path, long length, DateTime utcTime)
        {
            using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                fs.SetLength(length);
            }
            File.SetLastWriteTimeUtc(path, utcTime);
        }

        private static void TestRecorderLifecycle()
        {
            MediaStore.DeleteAll("recordings", "");
            var s = MediaStore.LoadSettings();
            s.RecordMaxStorageMB = 100;
            s.RecordOverflowPolicy = "ring";
            s.RecordDurationMinutes = 0;
            s.RecordContinuous = false;
            MediaStore.SaveSettings(s);

            FakeSession lastFake = null;
            ScreenRecorder.SupervisorPollMs = 50;
            ScreenRecorder.SessionFactory = delegate(RecordingRequest req, string name, string path)
            {
                lastFake = new FakeSession(name, path, 4096);
                return lastFake;
            };

            string err;
            Check(ScreenRecorder.Start(0, s, out err), "ScreenRecorder.Start succeeds: " + err);
            Check(ScreenRecorder.IsRecording, "ScreenRecorder reports active recording");

            string dupErr;
            Check(!ScreenRecorder.Start(0, s, out dupErr), "Duplicate Start rejected while recording");

            RecordingSnapshot snap = ScreenRecorder.GetSnapshot();
            Check(snap.Recording && snap.File == lastFake.FileName && snap.AudioNote == "시스템 소리 + 마이크",
                "Snapshot reports active file and audio note");

            string completedFile; long completedSize; string stopErr;
            Check(ScreenRecorder.Stop(out completedFile, out completedSize, out stopErr), "ScreenRecorder.Stop succeeds");
            Check(lastFake.GracefulStopped, "Stop invokes StopGracefully on active session");
            Check(!ScreenRecorder.IsRecording, "IsRecording false after Stop");
            Check(completedFile == lastFake.FileName && completedSize == 4100, "Stop returns finalized file and updated size");

            // 비정상 종료(크래시) 감지 후 녹화 파일 보존 확인
            Check(ScreenRecorder.Start(0, s, out err), "Restart recording for crash simulation");
            FakeSession crashed = lastFake;
            crashed.SimulateCrash();
            Thread.Sleep(250);
            Check(!ScreenRecorder.IsRecording, "Supervisor detects crashed recording session");
            Check(File.Exists(crashed.FilePath) && new FileInfo(crashed.FilePath).Length > 0, "Crashed recording file preserved on disk");

            // 설정 시간 단발 녹화: 지정 시간 후 자동 종료 및 저장 확인
            ScreenRecorder.DurationUnitSeconds = 0.25;
            try
            {
                s.RecordDurationMinutes = 1;
                s.RecordContinuous = false;
                MediaStore.SaveSettings(s);
                Check(ScreenRecorder.Start(0, s, out err), "Timed single-shot recording starts");
                FakeSession timed = lastFake;
                Thread.Sleep(600);
                Check(!ScreenRecorder.IsRecording, "Timed single-shot recording stops automatically when duration elapses");
                Check(timed.GracefulStopped && File.Exists(timed.FilePath), "Timed recording saved gracefully");

                // 설정 시간 연속 분할(링) 녹화: 만료 후 자동으로 2번째 구간으로 전환
                s.RecordDurationMinutes = 1;
                s.RecordContinuous = true;
                MediaStore.SaveSettings(s);
                int createdSegments = 0;
                ScreenRecorder.SessionFactory = delegate(RecordingRequest req, string name, string path)
                {
                    createdSegments++;
                    lastFake = new FakeSession(name, path, 2048);
                    return lastFake;
                };
                Check(ScreenRecorder.Start(0, s, out err), "Continuous timed recording starts");
                Thread.Sleep(700);
                Check(createdSegments >= 2 && ScreenRecorder.IsRecording, "Continuous recording rotates into next segment automatically (" + createdSegments + ")");
                Check(ScreenRecorder.Stop(out completedFile, out completedSize, out stopErr), "Continuous recording stops cleanly on manual Stop");
            }
            finally
            {
                ScreenRecorder.DurationUnitSeconds = 60.0;
            }
        }

        private static void TestHttpApiAndSecurity()
        {
            MediaStore.DeleteAll("captures", "");
            ScreenRecorder.CaptureProvider = delegate(int screen, string format) { return TinyPng(77); };

            Config.Reload();
            var server = new Server();
            int port = FreePort();
            Check(server.Start(port, false), "Isolated HTTP Server starts on temporary port " + port);
            try
            {
                // 1) 비인증 요청은 JSON 대신 로그인 화면을 반환한다.
                string unauth = HttpRaw(port, "GET", "/rec/status", null, null, null);
                Check(unauth.IndexOf("text/html", StringComparison.OrdinalIgnoreCase) >= 0 && unauth.IndexOf("\"recording\"", StringComparison.Ordinal) < 0,
                    "Unauthenticated /rec/status does not expose recording state");

                Session sess = Auth.CreateSession("testuser", "127.0.0.1");
                string cookie = "rcsid=" + sess.Token;

                // 2) X-RC-Rec 헤더 없는 POST 는 403 거부 (CSRF 방지)
                string noHdr = HttpRaw(port, "POST", "/rec/capture", cookie, null, "{}");
                Check(noHdr.StartsWith("HTTP/1.1 403"), "POST /rec/capture without X-RC-Rec header rejected with 403");

                // 3) 인증 + X-RC-Rec: 1 로 설정 저장 및 캡처 수행
                var ser = new JavaScriptSerializer();
                string setResp = HttpRaw(port, "POST", "/rec/settings", cookie, "X-RC-Rec: 1\r\nContent-Type: application/json\r\n",
                    "{\"captureMaxCount\":5,\"capturePolicy\":\"ring\",\"captureFormat\":\"png\",\"captureAutoDownload\":true}");
                Check(setResp.StartsWith("HTTP/1.1 200") && setResp.Contains("\"ok\":true"), "POST /rec/settings succeeds");

                string capResp = HttpRaw(port, "POST", "/rec/capture", cookie, "X-RC-Rec: 1\r\nContent-Type: application/json\r\n", "{\"screen\":0}");
                Check(capResp.StartsWith("HTTP/1.1 200") && capResp.Contains("\"cap_001.png\""), "POST /rec/capture creates cap_001.png");

                // 4) Range 이어받기 다운로드 확인 (206 Partial Content)
                string rangeResp = HttpRaw(port, "GET", "/rec/file?kind=captures&name=cap_001.png", cookie, "Range: bytes=0-7\r\n", null);
                Check(rangeResp.StartsWith("HTTP/1.1 206") && rangeResp.Contains("Content-Range: bytes 0-7/12"),
                    "GET /rec/file supports HTTP Range resume (206)");

                // 5) 경로 이탈 파일 요청 거부 (404)
                string badFile = HttpRaw(port, "GET", "/rec/file?kind=captures&name=..%2Fmedia-settings.json", cookie, null, null);
                Check(badFile.StartsWith("HTTP/1.1 404"), "GET /rec/file blocks path traversal with 404");

                // 6) 삭제 확인
                string delResp = HttpRaw(port, "POST", "/rec/delete", cookie, "X-RC-Rec: 1\r\nContent-Type: application/json\r\n",
                    "{\"kind\":\"captures\",\"name\":\"cap_001.png\"}");
                Check(delResp.StartsWith("HTTP/1.1 200") && delResp.Contains("\"ok\":true"), "POST /rec/delete removes capture");
            }
            finally
            {
                server.Stop();
            }
        }

        private static void TestRealFfmpegCrashResilience(string workDir, string ffmpegPath)
        {
            string outGraceful = Path.Combine(workDir, "real_graceful.mp4");
            string outKilled = Path.Combine(workDir, "real_killed.mp4");

            // 1) 정상 종료('q' 전송) fMP4 + AAC 녹화 검증
            var p1 = new Process
            {
                StartInfo = new ProcessStartInfo(ffmpegPath,
                    "-hide_banner -loglevel error -re -f lavfi -i testsrc=duration=10:size=320x240:rate=15 " +
                    "-f lavfi -i sine=frequency=440:duration=10:sample_rate=48000 " +
                    "-c:v libopenh264 -b:v 500k -g 15 -c:a aac -b:a 128k " +
                    "-f mp4 -movflags +frag_keyframe+empty_moov+default_base_moof -flush_packets 1 -y \"" + outGraceful + "\"")
                {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardError = true
                }
            };
            p1.Start();
            Thread.Sleep(2500);
            p1.StandardInput.Write("q\n");
            p1.StandardInput.Flush();
            Check(p1.WaitForExit(5000), "Real FFmpeg exits cleanly on stdin 'q'");
            Check(File.Exists(outGraceful) && new FileInfo(outGraceful).Length > 4096, "Gracefully stopped fMP4 written to disk");
            Check(VerifyDecode(ffmpegPath, outGraceful), "Gracefully stopped fMP4 decodes with zero errors");

            // 2) 전원 차단 / 프로세스 강제 종료(Kill) 시뮬레이션 fMP4 복구 검증
            var p2 = new Process
            {
                StartInfo = new ProcessStartInfo(ffmpegPath,
                    "-hide_banner -loglevel error -re -f lavfi -i testsrc=duration=10:size=320x240:rate=15 " +
                    "-f lavfi -i sine=frequency=660:duration=10:sample_rate=48000 " +
                    "-c:v libopenh264 -b:v 500k -g 15 -c:a aac -b:a 128k " +
                    "-f mp4 -movflags +frag_keyframe+empty_moov+default_base_moof -flush_packets 1 -y \"" + outKilled + "\"")
                {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true
                }
            };
            p2.Start();
            Thread.Sleep(3000);
            if (!p2.HasExited) { p2.Kill(); p2.WaitForExit(3000); }
            Check(File.Exists(outKilled) && new FileInfo(outKilled).Length > 4096, "Abruptly killed fMP4 has flushed data on disk");
            Check(VerifyDecode(ffmpegPath, outKilled), "Abruptly killed fMP4 decodes cleanly up to last flushed fragment");
        }

        private static bool VerifyDecode(string ffmpegPath, string mp4Path)
        {
            var p = new Process
            {
                StartInfo = new ProcessStartInfo(ffmpegPath, "-hide_banner -v error -i \"" + mp4Path + "\" -f null -")
                {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true
                }
            };
            p.Start();
            string err = p.StandardError.ReadToEnd();
            p.WaitForExit(10000);
            return p.ExitCode == 0 && string.IsNullOrEmpty(err.Trim());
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
