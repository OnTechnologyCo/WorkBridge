// GitHub Releases 기반 무인 자동 업데이트.
//
// 보안 경계:
//   - SYSTEM/관리자 컨텍스트의 대리 프로세스(Agent)에서만 자동 설치를 수행한다.
//   - 저장소(owner/repo)는 ConfigProtection 보호 설정(settings.txt)에서만 읽는다.
//   - GitHub 공식 HTTPS 호스트만 허용하며 리다이렉트마다 호스트와 HTTPS를 다시 검증한다.
//   - 같은 릴리즈의 SHA256SUMS.txt 또는 WorkBridge.build.json으로 SHA-256을 필수 검증한다.
//   - 검증된 설치 파일은 보호된 ProgramData\WorkBridge\updates 폴더에만 보관 후 실행한다.
//   - 활성 화면 접속자·브릿지 중계·파일 업로드가 0일 때만 무인 설치를 시작한다.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using WorkBridgeSecrets;

namespace WorkBridge
{
    internal sealed class ReleaseInfo
    {
        internal string TagName = "";
        internal Version Version;
        internal string SetupAssetName = "";
        internal string SetupUrl = "";
        internal long SetupSize;
        internal string ChecksumAssetName = "";
        internal string ChecksumUrl = "";
        internal string ExpectedSha256 = "";
    }

    internal enum UpdateCheckOutcome
    {
        Disabled,
        InvalidRepo,
        UpToDate,
        UpdateAvailable,
        DeferredBusy,
        SkippedBackoff,
        Installed,
        Failed
    }

    internal sealed class UpdateCheckResult
    {
        internal UpdateCheckOutcome Outcome;
        internal string Message = "";
        internal ReleaseInfo Release;
    }

    internal static class AutoUpdater
    {
        internal const string DefaultRepo = "OnTechnologyCo/WorkBridge";
        internal const string RepoKey = "update_repo";
        internal const string EnabledKey = "update_enabled";
        internal const string StatusKey = "update_status";
        internal const string SetupAssetFileName = "WorkBridge_Setup.exe";
        internal const string ShaSumsAssetFileName = "SHA256SUMS.txt";
        internal const string ManifestAssetFileName = "WorkBridge.build.json";
        internal const string SilentArgs = "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART";
        internal const long MaxSetupBytes = 512L * 1024 * 1024;
        internal const long MinSetupBytes = 1024;
        internal const int MaxTextBytes = 2 * 1024 * 1024;
        internal const int MaxRedirects = 5;
        internal const int MaxFailuresPerVersion = 3;

        private static readonly TimeSpan InitialDelay = TimeSpan.FromMinutes(2);
        private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(6);
        private static readonly TimeSpan BusyRetryInterval = TimeSpan.FromMinutes(15);
        private static readonly Regex RepoPattern = new Regex(@"\A[A-Za-z0-9_.-]{1,100}/[A-Za-z0-9_.-]{1,100}\z", RegexOptions.Compiled);
        private static readonly Regex Sha256Pattern = new Regex(@"\A[0-9a-fA-F]{64}\z", RegexOptions.Compiled);
        private static readonly HashSet<string> AllowedHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "api.github.com",
            "github.com",
            "objects.githubusercontent.com",
            "release-assets.githubusercontent.com",
            "github-releases.githubusercontent.com"
        };

        private static readonly object Gate = new object();
        private static bool started;
        private static readonly Dictionary<string, int> FailureCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        // 테스트 격리용 훅. 운영에서는 기본값을 그대로 사용한다.
        internal static Func<string, string> TestFetchText;
        internal static Func<string, string, long, bool> TestDownloadFile;
        internal static Func<string, string, int> TestLaunchInstaller;
        internal static string TestStageDirectory;
        internal static string TestCurrentVersion;
        internal static bool TestSkipAdminCheck;

        internal static bool IsEnabled { get { return Config.Get(EnabledKey) == "1" && IsValidRepo(ConfiguredRepo); } }
        internal static string ConfiguredRepo
        {
            get
            {
                string raw = (Config.Get(RepoKey) ?? "").Trim();
                return raw.Length > 0 ? raw : DefaultRepo;
            }
        }
        internal static string LastStatus { get { return (Config.Get(StatusKey) ?? "").Trim(); } }

        internal static string DefaultStageDirectory
        {
            get
            {
                string root = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
                if (string.IsNullOrEmpty(root)) throw new IOException("공용 데이터 경로를 찾지 못했습니다.");
                return Path.Combine(root, "WorkBridge", "updates");
            }
        }

        internal static bool IsValidRepo(string repo)
        {
            if (string.IsNullOrWhiteSpace(repo)) return false;
            repo = repo.Trim();
            if (!RepoPattern.IsMatch(repo)) return false;
            string[] parts = repo.Split('/');
            if (parts.Length != 2) return false;
            return parts[0] != "." && parts[0] != ".." && parts[1] != "." && parts[1] != "..";
        }

        internal static bool IsAllowedDownloadUrl(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return false;
            Uri uri;
            if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out uri)) return false;
            if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) return false;
            if (!string.IsNullOrEmpty(uri.UserInfo)) return false;
            if (!uri.IsDefaultPort) return false;
            return AllowedHosts.Contains(uri.Host);
        }

        internal static bool TryParseVersion(string text, out Version version)
        {
            version = null;
            if (string.IsNullOrWhiteSpace(text)) return false;
            string raw = text.Trim();
            if (raw.StartsWith("v", StringComparison.OrdinalIgnoreCase)) raw = raw.Substring(1);
            // 프리릴리즈(-alpha, -rc1)나 빌드 메타데이터(+)가 붙은 태그는 무인 자동 업데이트 대상에서 제외한다.
            if (raw.IndexOf('-') >= 0 || raw.IndexOf('+') >= 0) return false;
            string[] parts = raw.Split('.');
            if (parts.Length < 2 || parts.Length > 4) return false;
            int[] nums = new int[4];
            for (int i = 0; i < parts.Length; i++)
            {
                int n;
                if (parts[i].Length == 0 || !int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out n) || n < 0)
                    return false;
                nums[i] = n;
            }
            version = new Version(nums[0], nums[1], nums[2], nums[3]);
            return true;
        }

        internal static bool IsNewerVersion(Version current, Version candidate)
        {
            if (current == null || candidate == null) return false;
            return candidate.CompareTo(current) > 0;
        }

        internal static string ParseSha256FromText(string checksumAssetName, string content, string targetFileName)
        {
            if (string.IsNullOrWhiteSpace(content) || string.IsNullOrWhiteSpace(targetFileName)) return "";
            if (string.Equals(checksumAssetName, ManifestAssetFileName, StringComparison.OrdinalIgnoreCase))
                return ParseSha256FromManifest(content, targetFileName);

            string[] lines = content.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string rawLine in lines)
            {
                string line = rawLine.Trim();
                if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal)) continue;
                Match m = Regex.Match(line, @"\A([0-9a-fA-F]{64})\s+\*?(.+)\z");
                if (!m.Success) continue;
                string hash = m.Groups[1].Value.ToLowerInvariant();
                string file = m.Groups[2].Value.Trim().Replace('\\', '/');
                if (file.StartsWith("./", StringComparison.Ordinal)) file = file.Substring(2);
                string baseName = Path.GetFileName(file);
                if (string.Equals(file, targetFileName, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(baseName, targetFileName, StringComparison.OrdinalIgnoreCase))
                    return hash;
            }
            return "";
        }

        private static string ParseSha256FromManifest(string json, string targetFileName)
        {
            try
            {
                var serializer = new JavaScriptSerializer { MaxJsonLength = MaxTextBytes };
                var root = serializer.DeserializeObject(json) as IDictionary<string, object>;
                if (root == null || !root.ContainsKey("Outputs")) return "";
                var outputs = root["Outputs"] as IEnumerable;
                if (outputs == null) return "";
                foreach (object item in outputs)
                {
                    var map = item as IDictionary<string, object>;
                    if (map == null) continue;
                    string name = DictString(map, "Name");
                    string sha = DictString(map, "SHA256");
                    if (string.Equals(name, targetFileName, StringComparison.OrdinalIgnoreCase) && Sha256Pattern.IsMatch(sha))
                        return sha.ToLowerInvariant();
                }
            }
            catch { }
            return "";
        }

        internal static ReleaseInfo ParseReleaseJson(string json, out string error)
        {
            error = "";
            if (string.IsNullOrWhiteSpace(json)) { error = "GitHub 릴리즈 응답이 비어 있습니다."; return null; }
            IDictionary<string, object> root;
            try
            {
                var serializer = new JavaScriptSerializer { MaxJsonLength = MaxTextBytes };
                root = serializer.DeserializeObject(json) as IDictionary<string, object>;
            }
            catch (Exception ex)
            {
                error = "GitHub 릴리즈 JSON 구문 오류: " + ex.Message;
                return null;
            }
            if (root == null) { error = "GitHub 릴리즈 형식이 올바르지 않습니다."; return null; }
            if (DictBool(root, "draft")) { error = "초안(draft) 릴리즈는 무시합니다."; return null; }
            if (DictBool(root, "prerelease")) { error = "프리릴리즈는 무인 자동 업데이트 대상이 아닙니다."; return null; }

            string tag = DictString(root, "tag_name");
            Version parsedVersion;
            if (!TryParseVersion(tag, out parsedVersion))
            {
                error = "릴리즈 태그 버전을 해석할 수 없습니다: " + tag;
                return null;
            }

            var assets = root.ContainsKey("assets") ? root["assets"] as IEnumerable : null;
            if (assets == null) { error = "릴리즈에 첨부 파일이 없습니다."; return null; }

            var info = new ReleaseInfo { TagName = tag, Version = parsedVersion };
            foreach (object obj in assets)
            {
                var asset = obj as IDictionary<string, object>;
                if (asset == null) continue;
                string name = DictString(asset, "name");
                string url = DictString(asset, "browser_download_url");
                long size = DictLong(asset, "size");
                if (string.Equals(name, SetupAssetFileName, StringComparison.OrdinalIgnoreCase))
                {
                    info.SetupAssetName = name;
                    info.SetupUrl = url;
                    info.SetupSize = size;
                }
                else if (string.Equals(name, ShaSumsAssetFileName, StringComparison.OrdinalIgnoreCase))
                {
                    info.ChecksumAssetName = name;
                    info.ChecksumUrl = url;
                }
                else if (string.IsNullOrEmpty(info.ChecksumUrl) &&
                         string.Equals(name, ManifestAssetFileName, StringComparison.OrdinalIgnoreCase))
                {
                    info.ChecksumAssetName = name;
                    info.ChecksumUrl = url;
                }
            }

            if (string.IsNullOrEmpty(info.SetupUrl))
            {
                error = "릴리즈에 " + SetupAssetFileName + " 파일이 없습니다.";
                return null;
            }
            if (!IsAllowedDownloadUrl(info.SetupUrl))
            {
                error = "허용되지 않은 설치 파일 다운로드 주소입니다.";
                return null;
            }
            if (info.SetupSize > MaxSetupBytes)
            {
                error = "설치 파일 크기가 허용 한도(512MB)를 초과합니다.";
                return null;
            }
            if (string.IsNullOrEmpty(info.ChecksumUrl))
            {
                error = "릴리즈에 필수 체크섬 파일(" + ShaSumsAssetFileName + " 또는 " + ManifestAssetFileName + ")이 없습니다.";
                return null;
            }
            if (!IsAllowedDownloadUrl(info.ChecksumUrl))
            {
                error = "허용되지 않은 체크섬 다운로드 주소입니다.";
                return null;
            }
            return info;
        }

        // UI 설정창에서 저장소 연결·릴리즈·체크섬 유효성을 읽기 전용으로 확인한다.
        internal static UpdateCheckResult ProbeRelease(string repo)
        {
            if (!IsValidRepo(repo))
                return new UpdateCheckResult { Outcome = UpdateCheckOutcome.InvalidRepo, Message = "저장소는 owner/repo 형식이어야 합니다." };

            Version current;
            string currentText = TestCurrentVersion ?? MainForm.Version;
            if (!TryParseVersion(currentText, out current))
                return new UpdateCheckResult { Outcome = UpdateCheckOutcome.Failed, Message = "현재 버전 정보를 해석하지 못했습니다." };

            try
            {
                string apiUrl = "https://api.github.com/repos/" + repo.Trim() + "/releases/latest";
                string releaseJson = FetchText(apiUrl);
                string parseError;
                ReleaseInfo release = ParseReleaseJson(releaseJson, out parseError);
                if (release == null)
                    return new UpdateCheckResult { Outcome = UpdateCheckOutcome.Failed, Message = parseError };

                string checksumBody = FetchText(release.ChecksumUrl);
                string expectedHash = ParseSha256FromText(release.ChecksumAssetName, checksumBody, SetupAssetFileName);
                if (!Sha256Pattern.IsMatch(expectedHash))
                    return new UpdateCheckResult
                    {
                        Outcome = UpdateCheckOutcome.Failed,
                        Release = release,
                        Message = release.ChecksumAssetName + "에서 " + SetupAssetFileName + "의 SHA-256 해시를 찾지 못했습니다."
                    };
                release.ExpectedSha256 = expectedHash;

                if (!IsNewerVersion(current, release.Version))
                    return new UpdateCheckResult
                    {
                        Outcome = UpdateCheckOutcome.UpToDate,
                        Release = release,
                        Message = "최신 버전입니다 (현재 v" + currentText + ", 릴리즈 " + release.TagName + ")."
                    };

                return new UpdateCheckResult
                {
                    Outcome = UpdateCheckOutcome.UpdateAvailable,
                    Release = release,
                    Message = "새 버전 확인됨: " + release.TagName + " (현재 v" + currentText + ", SHA-256 준비됨)"
                };
            }
            catch (Exception ex)
            {
                return new UpdateCheckResult { Outcome = UpdateCheckOutcome.Failed, Message = "릴리즈 확인 실패: " + ex.Message };
            }
        }

        // 대리 프로세스(SYSTEM)에서 호출되는 1회 점검 및 무인 설치 절차.
        internal static UpdateCheckResult CheckAndApplyOnce(string repo, bool enabled, Func<bool> isBusy, Action<string> log)
        {
            if (!enabled)
                return new UpdateCheckResult { Outcome = UpdateCheckOutcome.Disabled, Message = "자동 업데이트가 꺼져 있습니다." };
            if (!IsValidRepo(repo))
                return new UpdateCheckResult { Outcome = UpdateCheckOutcome.InvalidRepo, Message = "자동 업데이트 저장소 형식이 올바르지 않습니다." };
            if (!TestSkipAdminCheck && !ConfigProtection.IsAdministrator)
                return new UpdateCheckResult { Outcome = UpdateCheckOutcome.Failed, Message = "관리자 또는 SYSTEM 권한에서만 자동 업데이트를 실행할 수 있습니다." };

            UpdateCheckResult probe = ProbeRelease(repo);
            if (probe.Outcome != UpdateCheckOutcome.UpdateAvailable)
                return probe;

            ReleaseInfo release = probe.Release;
            string versionKey = release.Version.ToString();
            lock (Gate)
            {
                int fails;
                if (FailureCounts.TryGetValue(versionKey, out fails) && fails >= MaxFailuresPerVersion)
                    return new UpdateCheckResult
                    {
                        Outcome = UpdateCheckOutcome.SkippedBackoff,
                        Release = release,
                        Message = "릴리즈 " + release.TagName + " 자동 설치를 여러 번 실패해 재시도를 잠시 중단합니다."
                    };
            }

            if (isBusy != null && isBusy())
                return new UpdateCheckResult
                {
                    Outcome = UpdateCheckOutcome.DeferredBusy,
                    Release = release,
                    Message = "새 버전(" + release.TagName + ")이 있으나 활성 접속이 있어 대기합니다."
                };

            string stageDir = TestStageDirectory ?? DefaultStageDirectory;
            string tempPath = null;
            try
            {
                PrepareStageDirectory(stageDir);
                CleanupOldInstallers(stageDir, release.Version.ToString());

                string targetPath = Path.Combine(stageDir, "WorkBridge_Setup-" + release.Version + ".exe");
                bool alreadyVerified = false;
                if (File.Exists(targetPath) && (File.GetAttributes(targetPath) & FileAttributes.ReparsePoint) == 0)
                {
                    if (string.Equals(ComputeFileSha256(targetPath), release.ExpectedSha256, StringComparison.OrdinalIgnoreCase))
                        alreadyVerified = true;
                    else
                        try { File.Delete(targetPath); } catch { }
                }

                if (!alreadyVerified)
                {
                    if (log != null) log("자동 업데이트 다운로드 시작: " + release.TagName);
                    tempPath = Path.Combine(stageDir, "WorkBridge_Setup-" + release.Version + "-" + Guid.NewGuid().ToString("N") + ".tmp");
                    DownloadFile(release.SetupUrl, tempPath, MaxSetupBytes);

                    long actualLength = new FileInfo(tempPath).Length;
                    if (actualLength < MinSetupBytes || actualLength > MaxSetupBytes)
                        throw new IOException("다운로드된 설치 파일 크기가 비정상입니다.");

                    string actualSha = ComputeFileSha256(tempPath);
                    if (!string.Equals(actualSha, release.ExpectedSha256, StringComparison.OrdinalIgnoreCase))
                    {
                        RecordFailure(versionKey);
                        throw new IOException("설치 파일 SHA-256 검증 실패 (기대값과 일치하지 않음).");
                    }

                    if (File.Exists(targetPath)) File.Delete(targetPath);
                    File.Move(tempPath, targetPath);
                    tempPath = null;
                }

                // 다운로드 도중 사용자가 접속했을 수 있으므로 실행 직전에 한 번 더 확인한다.
                if (isBusy != null && isBusy())
                    return new UpdateCheckResult
                    {
                        Outcome = UpdateCheckOutcome.DeferredBusy,
                        Release = release,
                        Message = "설치 파일 검증 완료(" + release.TagName + "), 활성 접속 종료 후 설치합니다."
                    };

                if (!TestSkipAdminCheck)
                    ConfigProtection.Verify(stageDir, true, false);
                if ((File.GetAttributes(targetPath) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("설치 파일에 재분석 지점을 사용할 수 없습니다.");

                if (log != null) log("자동 업데이트 SHA-256 검증 통과. 무인 설치를 시작합니다: " + release.TagName);
                int launchCode = LaunchInstaller(targetPath, SilentArgs);
                if (launchCode != 0)
                {
                    RecordFailure(versionKey);
                    return new UpdateCheckResult
                    {
                        Outcome = UpdateCheckOutcome.Failed,
                        Release = release,
                        Message = "자동 업데이트 설치 시작 실패 (종료 코드 " + launchCode + ")."
                    };
                }

                return new UpdateCheckResult
                {
                    Outcome = UpdateCheckOutcome.Installed,
                    Release = release,
                    Message = "자동 업데이트 무인 설치 실행 완료: " + release.TagName
                };
            }
            catch (Exception ex)
            {
                RecordFailure(versionKey);
                return new UpdateCheckResult
                {
                    Outcome = UpdateCheckOutcome.Failed,
                    Release = release,
                    Message = "자동 업데이트 실패: " + ex.Message
                };
            }
            finally
            {
                if (!string.IsNullOrEmpty(tempPath) && File.Exists(tempPath))
                    try { File.Delete(tempPath); } catch { }
            }
        }

        internal static void Start(Func<bool> isBusy, Action<string> log)
        {
            lock (Gate)
            {
                if (started) return;
                started = true;
            }
            var worker = new Thread(delegate ()
            {
                // 서비스 시작 직후 네트워크·터널 초기화를 방해하지 않도록 잠시 대기한다.
                Thread.Sleep(InitialDelay);
                while (true)
                {
                    TimeSpan wait = CheckInterval;
                    try
                    {
                        Config.Reload();
                        string repo = ConfiguredRepo;
                        bool enabled = Config.Get(EnabledKey) == "1";
                        if (enabled && IsValidRepo(repo))
                        {
                            UpdateCheckResult result = CheckAndApplyOnce(repo, true, isBusy, log);
                            string stamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + " · " + result.Message;
                            try { Config.Set(StatusKey, stamp); } catch { }
                            if (log != null && (result.Outcome == UpdateCheckOutcome.Installed ||
                                                result.Outcome == UpdateCheckOutcome.DeferredBusy ||
                                                result.Outcome == UpdateCheckOutcome.Failed))
                                log(result.Message);

                            if (result.Outcome == UpdateCheckOutcome.DeferredBusy)
                                wait = BusyRetryInterval;
                        }
                    }
                    catch (Exception ex)
                    {
                        if (log != null) log("자동 업데이트 확인 오류: " + ex.Message);
                    }
                    Thread.Sleep(wait);
                }
            });
            worker.IsBackground = true;
            worker.Name = "WorkBridge.AutoUpdater";
            worker.Start();
        }

        internal static void ResetFailureTrackingForTests()
        {
            lock (Gate) FailureCounts.Clear();
        }

        private static void RecordFailure(string versionKey)
        {
            lock (Gate)
            {
                int current;
                FailureCounts.TryGetValue(versionKey, out current);
                FailureCounts[versionKey] = current + 1;
            }
        }

        private static void PrepareStageDirectory(string stageDir)
        {
            ConfigProtection.CheckPath(stageDir);
            if (!Directory.Exists(stageDir)) Directory.CreateDirectory(stageDir);
            if (!TestSkipAdminCheck)
            {
                ConfigProtection.HardenDirectory(stageDir, false);
                ConfigProtection.Verify(stageDir, true, false);
            }
        }

        private static void CleanupOldInstallers(string stageDir, string keepVersion)
        {
            try
            {
                string keepFile = "WorkBridge_Setup-" + keepVersion + ".exe";
                foreach (string file in Directory.GetFiles(stageDir, "WorkBridge_Setup-*"))
                {
                    string name = Path.GetFileName(file);
                    if (string.Equals(name, keepFile, StringComparison.OrdinalIgnoreCase)) continue;
                    try { File.Delete(file); } catch { }
                }
            }
            catch { }
        }

        internal static string ComputeFileSha256(string path)
        {
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 256 * 1024))
            using (SHA256 sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "").ToLowerInvariant();
        }

        private static int LaunchInstaller(string setupPath, string arguments)
        {
            if (TestLaunchInstaller != null) return TestLaunchInstaller(setupPath, arguments);
            var psi = new ProcessStartInfo
            {
                FileName = setupPath,
                Arguments = arguments,
                WorkingDirectory = Path.GetDirectoryName(setupPath),
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using (Process p = Process.Start(psi))
            {
                if (p == null) return -1;
                // 설치 관리자가 WorkBridgeSvc를 중지하면서 이 프로세스를 종료하므로 완료를 무한 대기하지 않는다.
                // 즉시 비정상 종료(권한/손상 오류) 여부만 짧게 확인한다.
                if (p.WaitForExit(3000)) return p.ExitCode;
                return 0;
            }
        }

        private static void EnsureTls12()
        {
            try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; } catch { }
        }

        private static string FetchText(string url)
        {
            if (TestFetchText != null) return TestFetchText(url);
            EnsureTls12();
            using (HttpWebResponse resp = GetWithValidatedRedirects(url, 20000))
            using (Stream stream = resp.GetResponseStream())
            {
                if (stream == null) throw new IOException("빈 HTTP 응답");
                using (MemoryStream ms = new MemoryStream())
                {
                    byte[] buf = new byte[16384];
                    int total = 0, n;
                    while ((n = stream.Read(buf, 0, buf.Length)) > 0)
                    {
                        total += n;
                        if (total > MaxTextBytes) throw new IOException("응답 크기가 제한을 초과했습니다.");
                        ms.Write(buf, 0, n);
                    }
                    return Encoding.UTF8.GetString(ms.ToArray());
                }
            }
        }

        private static void DownloadFile(string url, string destinationPath, long maxBytes)
        {
            if (TestDownloadFile != null)
            {
                if (!TestDownloadFile(url, destinationPath, maxBytes))
                    throw new IOException("테스트 다운로드 실패");
                return;
            }
            EnsureTls12();
            using (HttpWebResponse resp = GetWithValidatedRedirects(url, 300000))
            using (Stream input = resp.GetResponseStream())
            using (FileStream output = new FileStream(destinationPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 256 * 1024))
            {
                if (input == null) throw new IOException("다운로드 스트림을 열지 못했습니다.");
                byte[] buf = new byte[65536];
                long total = 0;
                int n;
                while ((n = input.Read(buf, 0, buf.Length)) > 0)
                {
                    total += n;
                    if (total > maxBytes) throw new IOException("설치 파일 크기가 허용 한도를 초과했습니다.");
                    output.Write(buf, 0, n);
                }
                output.Flush(true);
            }
        }

        private static HttpWebResponse GetWithValidatedRedirects(string url, int timeoutMs)
        {
            string current = url;
            for (int hop = 0; hop <= MaxRedirects; hop++)
            {
                if (!IsAllowedDownloadUrl(current))
                    throw new IOException("허용되지 않은 HTTPS 주소입니다: " + current);

                var req = (HttpWebRequest)WebRequest.Create(current);
                req.Method = "GET";
                req.AllowAutoRedirect = false;
                req.Timeout = timeoutMs;
                req.ReadWriteTimeout = timeoutMs;
                req.UserAgent = "WorkBridge/" + MainForm.Version;
                req.Accept = current.IndexOf("api.github.com", StringComparison.OrdinalIgnoreCase) >= 0
                    ? "application/vnd.github+json"
                    : "application/octet-stream";

                HttpWebResponse resp;
                try { resp = (HttpWebResponse)req.GetResponse(); }
                catch (WebException wex)
                {
                    HttpWebResponse errResp = wex.Response as HttpWebResponse;
                    if (errResp != null)
                    {
                        int code = (int)errResp.StatusCode;
                        errResp.Dispose();
                        throw new IOException("GitHub HTTP 오류 " + code);
                    }
                    throw;
                }

                int status = (int)resp.StatusCode;
                if (status == 301 || status == 302 || status == 303 || status == 307 || status == 308)
                {
                    string loc = resp.Headers["Location"];
                    resp.Dispose();
                    if (string.IsNullOrWhiteSpace(loc)) throw new IOException("리다이렉트 위치가 비어 있습니다.");
                    Uri nextUri;
                    if (!Uri.TryCreate(new Uri(current), loc, out nextUri))
                        throw new IOException("리다이렉트 주소를 해석할 수 없습니다.");
                    current = nextUri.AbsoluteUri;
                    continue;
                }
                if (status < 200 || status >= 300)
                {
                    resp.Dispose();
                    throw new IOException("GitHub 응답 상태 오류: HTTP " + status);
                }
                return resp;
            }
            throw new IOException("리다이렉트 횟수가 제한을 초과했습니다.");
        }

        private static string DictString(IDictionary<string, object> map, string key)
        {
            object val;
            if (map == null || !map.TryGetValue(key, out val) || val == null) return "";
            return Convert.ToString(val, CultureInfo.InvariantCulture).Trim();
        }

        private static bool DictBool(IDictionary<string, object> map, string key)
        {
            object val;
            if (map == null || !map.TryGetValue(key, out val) || val == null) return false;
            if (val is bool) return (bool)val;
            bool b;
            return bool.TryParse(Convert.ToString(val, CultureInfo.InvariantCulture), out b) && b;
        }

        private static long DictLong(IDictionary<string, object> map, string key)
        {
            object val;
            if (map == null || !map.TryGetValue(key, out val) || val == null) return 0;
            try { return Convert.ToInt64(val, CultureInfo.InvariantCulture); }
            catch { return 0; }
        }
    }
}
