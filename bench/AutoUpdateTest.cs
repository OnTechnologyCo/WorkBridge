using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace WorkBridge
{
    internal static class AutoUpdateTest
    {
        private static int passed;
        private static void Check(bool condition, string label)
        {
            if (!condition) throw new Exception("FAIL: " + label);
            passed++;
            Console.WriteLine("PASS " + label);
        }

        private static string Sha256Bytes(byte[] data)
        {
            using (SHA256 sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "").ToLowerInvariant();
        }

        private static string MakeReleaseJson(string tag, bool draft, bool prerelease, string setupUrl, string checksumName, string checksumUrl)
        {
            var sb = new StringBuilder();
            sb.Append("{\"tag_name\":\"").Append(tag).Append("\"");
            sb.Append(",\"draft\":").Append(draft ? "true" : "false");
            sb.Append(",\"prerelease\":").Append(prerelease ? "true" : "false");
            sb.Append(",\"assets\":[");
            bool first = true;
            if (!string.IsNullOrEmpty(setupUrl))
            {
                sb.Append("{\"name\":\"WorkBridge_Setup.exe\",\"size\":2048,\"browser_download_url\":\"").Append(setupUrl).Append("\"}");
                first = false;
            }
            if (!string.IsNullOrEmpty(checksumName))
            {
                if (!first) sb.Append(",");
                sb.Append("{\"name\":\"").Append(checksumName).Append("\",\"size\":128,\"browser_download_url\":\"").Append(checksumUrl).Append("\"}");
            }
            sb.Append("]}");
            return sb.ToString();
        }

        public static int Main(string[] args)
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), "wb-autoupdate-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempRoot);
            try
            {
                // 1. Repo validation
                Check(AutoUpdater.IsValidRepo("ontech/WorkBridge"), "valid owner/repo accepted");
                Check(AutoUpdater.IsValidRepo("org-1.test/repo_2.0"), "valid punctuation owner/repo accepted");
                Check(!AutoUpdater.IsValidRepo(""), "empty repo rejected");
                Check(!AutoUpdater.IsValidRepo("https://github.com/ontech/WorkBridge"), "full URL repo rejected");
                Check(!AutoUpdater.IsValidRepo("../WorkBridge"), "dotdot owner rejected");
                Check(!AutoUpdater.IsValidRepo("ontech/.."), "dotdot repo rejected");
                Check(!AutoUpdater.IsValidRepo("ontech/WorkBridge/extra"), "multi-slash repo rejected");

                // 2. Host allowlist validation
                Check(AutoUpdater.IsAllowedDownloadUrl("https://api.github.com/repos/ontech/WorkBridge/releases/latest"), "api.github.com HTTPS allowed");
                Check(AutoUpdater.IsAllowedDownloadUrl("https://github.com/ontech/WorkBridge/releases/download/v1.10.0/WorkBridge_Setup.exe"), "github.com HTTPS allowed");
                Check(AutoUpdater.IsAllowedDownloadUrl("https://objects.githubusercontent.com/github-production-release-asset/123"), "objects.githubusercontent.com allowed");
                Check(AutoUpdater.IsAllowedDownloadUrl("https://release-assets.githubusercontent.com/item"), "release-assets.githubusercontent.com allowed");
                Check(!AutoUpdater.IsAllowedDownloadUrl("http://github.com/ontech/WorkBridge/releases/download/v1.10.0/WorkBridge_Setup.exe"), "plain HTTP rejected");
                Check(!AutoUpdater.IsAllowedDownloadUrl("https://evil.example.com/WorkBridge_Setup.exe"), "non-GitHub host rejected");
                Check(!AutoUpdater.IsAllowedDownloadUrl("https://user:pass@github.com/ontech/WorkBridge"), "userinfo URL rejected");
                Check(!AutoUpdater.IsAllowedDownloadUrl("https://github.com:8443/ontech/WorkBridge"), "non-default port rejected");

                // 3. Version parsing & comparison
                Version vCur, vNew, vSame, vOld, vPre;
                Check(AutoUpdater.TryParseVersion("1.9.9", out vCur), "parse 1.9.9");
                Check(AutoUpdater.TryParseVersion("v1.10.0", out vNew), "parse v1.10.0");
                Check(AutoUpdater.TryParseVersion("v1.9.9.0", out vSame), "parse v1.9.9.0");
                Check(AutoUpdater.TryParseVersion("1.9.8", out vOld), "parse 1.9.8");
                Check(!AutoUpdater.TryParseVersion("v1.10.0-beta.1", out vPre), "prerelease tag rejected");
                Check(AutoUpdater.IsNewerVersion(vCur, vNew), "1.10.0 is newer than 1.9.9");
                Check(!AutoUpdater.IsNewerVersion(vCur, vSame), "1.9.9.0 is not newer than 1.9.9");
                Check(!AutoUpdater.IsNewerVersion(vCur, vOld), "1.9.8 downgrade rejected");

                // 4. Checksum parsing (SHA256SUMS.txt & WorkBridge.build.json)
                byte[] fakeSetup = new byte[4096];
                new Random(42).NextBytes(fakeSetup);
                string goodHash = Sha256Bytes(fakeSetup);
                string wrongHash = Sha256Bytes(Encoding.UTF8.GetBytes("tampered-payload"));

                Check(AutoUpdater.ParseSha256FromText("SHA256SUMS.txt",
                    goodHash + "  WorkBridge_Setup.exe\n", "WorkBridge_Setup.exe") == goodHash,
                    "parse SHA256SUMS.txt standard line");
                Check(AutoUpdater.ParseSha256FromText("SHA256SUMS.txt",
                    goodHash.ToUpperInvariant() + " *dist/WorkBridge_Setup.exe\n", "WorkBridge_Setup.exe") == goodHash,
                    "parse SHA256SUMS.txt asterisk path line");
                Check(AutoUpdater.ParseSha256FromText("WorkBridge.build.json",
                    "{\"Outputs\":[{\"Name\":\"WorkBridge.exe\",\"SHA256\":\"" + wrongHash + "\"},{\"Name\":\"WorkBridge_Setup.exe\",\"SHA256\":\"" + goodHash.ToUpperInvariant() + "\"}]}",
                    "WorkBridge_Setup.exe") == goodHash,
                    "parse WorkBridge.build.json fallback hash");

                // 5. Release JSON validation
                string parseErr;
                string validSetupUrl = "https://github.com/ontech/WorkBridge/releases/download/v1.10.0/WorkBridge_Setup.exe";
                string validSumsUrl = "https://github.com/ontech/WorkBridge/releases/download/v1.10.0/SHA256SUMS.txt";
                string validManifestUrl = "https://github.com/ontech/WorkBridge/releases/download/v1.10.0/WorkBridge.build.json";

                Check(AutoUpdater.ParseReleaseJson(MakeReleaseJson("v1.10.0", true, false, validSetupUrl, "SHA256SUMS.txt", validSumsUrl), out parseErr) == null,
                    "draft release ignored");
                Check(AutoUpdater.ParseReleaseJson(MakeReleaseJson("v1.10.0", false, true, validSetupUrl, "SHA256SUMS.txt", validSumsUrl), out parseErr) == null,
                    "prerelease ignored");
                Check(AutoUpdater.ParseReleaseJson(MakeReleaseJson("v1.10.0", false, false, validSetupUrl, "", ""), out parseErr) == null,
                    "release without mandatory checksum rejected");
                Check(AutoUpdater.ParseReleaseJson(MakeReleaseJson("v1.10.0", false, false, "https://evil.example/WorkBridge_Setup.exe", "SHA256SUMS.txt", validSumsUrl), out parseErr) == null,
                    "release with disallowed setup host rejected");

                // 6. Isolated end-to-end updater flow
                AutoUpdater.TestCurrentVersion = "1.9.9";
                AutoUpdater.TestStageDirectory = Path.Combine(tempRoot, "updates");
                AutoUpdater.TestSkipAdminCheck = true;

                int launchCount = 0;
                string launchedPath = "";
                string launchedArgs = "";
                AutoUpdater.TestLaunchInstaller = delegate (string path, string launchArguments)
                {
                    launchCount++;
                    launchedPath = path;
                    launchedArgs = launchArguments;
                    return 0;
                };

                // 6a. Disabled
                UpdateCheckResult rDisabled = AutoUpdater.CheckAndApplyOnce("ontech/WorkBridge", false, delegate { return false; }, null);
                Check(rDisabled.Outcome == UpdateCheckOutcome.Disabled && launchCount == 0, "disabled updater skips check and launch");

                // 6b. Up-to-date
                AutoUpdater.TestFetchText = delegate (string url)
                {
                    if (url.EndsWith("/releases/latest", StringComparison.Ordinal))
                        return MakeReleaseJson("v1.9.9", false, false, validSetupUrl, "SHA256SUMS.txt", validSumsUrl);
                    return goodHash + "  WorkBridge_Setup.exe\n";
                };
                UpdateCheckResult rSame = AutoUpdater.CheckAndApplyOnce("ontech/WorkBridge", true, delegate { return false; }, null);
                Check(rSame.Outcome == UpdateCheckOutcome.UpToDate && launchCount == 0, "equal version does not reinstall");

                // 6c. Busy viewer defers update
                AutoUpdater.TestFetchText = delegate (string url)
                {
                    if (url.EndsWith("/releases/latest", StringComparison.Ordinal))
                        return MakeReleaseJson("v1.10.0", false, false, validSetupUrl, "SHA256SUMS.txt", validSumsUrl);
                    return goodHash + "  WorkBridge_Setup.exe\n";
                };
                AutoUpdater.TestDownloadFile = delegate (string url, string dst, long max)
                {
                    File.WriteAllBytes(dst, fakeSetup);
                    return true;
                };
                UpdateCheckResult rBusy = AutoUpdater.CheckAndApplyOnce("ontech/WorkBridge", true, delegate { return true; }, null);
                Check(rBusy.Outcome == UpdateCheckOutcome.DeferredBusy && launchCount == 0, "active viewer defers unattended update");

                // 6d. Hash mismatch deletes temp file and never launches
                AutoUpdater.ResetFailureTrackingForTests();
                AutoUpdater.TestFetchText = delegate (string url)
                {
                    if (url.EndsWith("/releases/latest", StringComparison.Ordinal))
                        return MakeReleaseJson("v1.10.0", false, false, validSetupUrl, "SHA256SUMS.txt", validSumsUrl);
                    return wrongHash + "  WorkBridge_Setup.exe\n";
                };
                UpdateCheckResult rBadHash = AutoUpdater.CheckAndApplyOnce("ontech/WorkBridge", true, delegate { return false; }, null);
                Check(rBadHash.Outcome == UpdateCheckOutcome.Failed && launchCount == 0, "SHA-256 mismatch aborts without launching");
                Check(Directory.GetFiles(AutoUpdater.TestStageDirectory, "*.tmp").Length == 0, "mismatched temp download cleaned up");

                // 6e. Viewer connects mid-download -> defers before launch
                AutoUpdater.ResetFailureTrackingForTests();
                AutoUpdater.TestFetchText = delegate (string url)
                {
                    if (url.EndsWith("/releases/latest", StringComparison.Ordinal))
                        return MakeReleaseJson("v1.10.0", false, false, validSetupUrl, "SHA256SUMS.txt", validSumsUrl);
                    return goodHash + "  WorkBridge_Setup.exe\n";
                };
                int busyChecks = 0;
                UpdateCheckResult rMidBusy = AutoUpdater.CheckAndApplyOnce("ontech/WorkBridge", true, delegate { busyChecks++; return busyChecks >= 2; }, null);
                Check(rMidBusy.Outcome == UpdateCheckOutcome.DeferredBusy && launchCount == 0, "viewer joining during download defers launch");

                // 6f. Valid update when idle (SHA256SUMS.txt)
                AutoUpdater.ResetFailureTrackingForTests();
                UpdateCheckResult rOk = AutoUpdater.CheckAndApplyOnce("ontech/WorkBridge", true, delegate { return false; }, null);
                Check(rOk.Outcome == UpdateCheckOutcome.Installed && launchCount == 1, "valid update downloads, verifies SHA-256, and launches once");
                Check(launchedArgs == AutoUpdater.SilentArgs, "silent Inno Setup args passed verbatim");
                Check(File.Exists(launchedPath) && AutoUpdater.ComputeFileSha256(launchedPath) == goodHash, "launched installer exists in protected stage with verified SHA-256");

                // 6g. Valid update via WorkBridge.build.json fallback
                AutoUpdater.ResetFailureTrackingForTests();
                AutoUpdater.TestFetchText = delegate (string url)
                {
                    if (url.EndsWith("/releases/latest", StringComparison.Ordinal))
                        return MakeReleaseJson("v1.10.1", false, false, validSetupUrl, "WorkBridge.build.json", validManifestUrl);
                    return "{\"Outputs\":[{\"Name\":\"WorkBridge_Setup.exe\",\"SHA256\":\"" + goodHash + "\"}]}";
                };
                UpdateCheckResult rManifest = AutoUpdater.CheckAndApplyOnce("ontech/WorkBridge", true, delegate { return false; }, null);
                Check(rManifest.Outcome == UpdateCheckOutcome.Installed && launchCount == 2, "manifest fallback verifies SHA-256 and installs");

                // 6h. Failure backoff prevents endless retries on broken release
                AutoUpdater.ResetFailureTrackingForTests();
                AutoUpdater.TestLaunchInstaller = delegate { return 7; };
                for (int i = 0; i < AutoUpdater.MaxFailuresPerVersion; i++)
                {
                    UpdateCheckResult rFail = AutoUpdater.CheckAndApplyOnce("ontech/WorkBridge", true, delegate { return false; }, null);
                    Check(rFail.Outcome == UpdateCheckOutcome.Failed, "failed launch attempt " + (i + 1) + " recorded");
                }
                UpdateCheckResult rBackoff = AutoUpdater.CheckAndApplyOnce("ontech/WorkBridge", true, delegate { return false; }, null);
                Check(rBackoff.Outcome == UpdateCheckOutcome.SkippedBackoff, "repeated failure enters backoff without retrying");

                Console.WriteLine("ALL " + passed + " AUTO-UPDATE CHECKS PASSED");
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex);
                return 1;
            }
            finally
            {
                try { if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true); } catch { }
            }
        }
    }
}
