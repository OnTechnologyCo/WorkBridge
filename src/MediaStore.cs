// 화면 녹화 및 캡처 파일 보관, 설정, 용량/링 정리 관리.
//
// 보안 설정(%ProgramData%\WorkBridge)과 분리된 별도 미디어 폴더(%ProgramData%\WorkBridgeMedia)를
// 사용해 설정 ACL 검증과 충돌하지 않도록 한다.
// 모든 파일 이름은 경로 이탈(.. / \ :)과 재분석 지점을 엄격히 차단한다.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace WorkBridge
{
    internal sealed class MediaSettings
    {
        public int RecordDurationMinutes = 0;        // 0 = 수동 중지, 1..1440 = 설정 시간(분)
        public bool RecordContinuous = false;        // 시간 만료 후 다음 파일로 연속(링) 녹화
        public bool RecordSystemAudio = true;        // 원격 PC 시스템 소리 녹음
        public bool RecordMicrophone = false;        // 원격 PC 마이크 녹음
        public int RecordFps = 15;                   // 10, 15, 24, 30
        public string RecordQuality = "medium";      // low, medium, high
        public int RecordMaxStorageMB = 2048;        // 최대 녹화 저장 용량 (MB)
        public string RecordOverflowPolicy = "ring"; // ring (오래된 파일 삭제) | stop (용량 도달 시 중지)
        public bool RecordAutoDownload = true;       // 녹화 종료 시 자동 다운로드

        public int CaptureMaxCount = 50;             // 최대 캡처 수량 (1..5000)
        public string CapturePolicy = "fifo";        // fifo (오래된 파일 삭제) | ring (링 슬롯 덮어쓰기)
        public string CaptureFormat = "png";         // png | jpg
        public bool CaptureAutoDownload = true;      // 캡처 시 자동 다운로드
        public int CaptureRingIndex = 0;             // 링 모드 마지막 슬롯 번호 (1..CaptureMaxCount)

        internal MediaSettings Clone()
        {
            return (MediaSettings)MemberwiseClone();
        }

        internal void Normalize()
        {
            if (RecordDurationMinutes < 0) RecordDurationMinutes = 0;
            if (RecordDurationMinutes > 1440) RecordDurationMinutes = 1440;
            if (RecordFps != 10 && RecordFps != 15 && RecordFps != 24 && RecordFps != 30) RecordFps = 15;
            if (RecordQuality != "low" && RecordQuality != "medium" && RecordQuality != "high") RecordQuality = "medium";
            if (RecordMaxStorageMB < 50) RecordMaxStorageMB = 50;
            if (RecordMaxStorageMB > 512000) RecordMaxStorageMB = 512000;
            if (RecordOverflowPolicy != "ring" && RecordOverflowPolicy != "stop") RecordOverflowPolicy = "ring";

            if (CaptureMaxCount < 1) CaptureMaxCount = 1;
            if (CaptureMaxCount > 5000) CaptureMaxCount = 5000;
            if (CapturePolicy != "fifo" && CapturePolicy != "ring") CapturePolicy = "fifo";
            if (CaptureFormat != "png" && CaptureFormat != "jpg") CaptureFormat = "png";
            if (CaptureRingIndex < 0) CaptureRingIndex = 0;
        }

        internal int VideoBitrateBps()
        {
            if (RecordQuality == "low") return 1500000;
            if (RecordQuality == "high") return 6000000;
            return 3000000;
        }
    }

    internal sealed class MediaFileItem
    {
        public string Name;
        public long Size;
        public long Time;
        public bool Active;
    }

    internal enum QuotaResult
    {
        Ok,
        LimitReached,
        LowDiskSpace
    }

    internal static class MediaStore
    {
        private static readonly object Gate = new object();
        private static MediaSettings cached;

        // 테스트 격리용 루트 경로 재정의. 운영에서는 null.
        internal static string RootOverride = null;
        internal static long MinFreeDiskBytes = 200L * 1024 * 1024;

        internal static string RootDir
        {
            get
            {
                if (!string.IsNullOrEmpty(RootOverride)) return RootOverride;
                string common = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
                if (!string.IsNullOrEmpty(common))
                {
                    string candidate = Path.Combine(common, "WorkBridgeMedia");
                    if (CanUseDirectory(candidate)) return candidate;
                }
                string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                return Path.Combine(string.IsNullOrEmpty(local) ? Path.GetTempPath() : local, "WorkBridgeMedia");
            }
        }

        internal static string RecordingsDir
        {
            get
            {
                string dir = Path.Combine(RootDir, "recordings");
                Directory.CreateDirectory(dir);
                return dir;
            }
        }

        internal static string CapturesDir
        {
            get
            {
                string dir = Path.Combine(RootDir, "captures");
                Directory.CreateDirectory(dir);
                return dir;
            }
        }

        private static string SettingsPath
        {
            get
            {
                string root = RootDir;
                Directory.CreateDirectory(root);
                return Path.Combine(root, "media-settings.json");
            }
        }

        private static bool CanUseDirectory(string path)
        {
            try
            {
                Directory.CreateDirectory(path);
                string probe = Path.Combine(path, ".write-" + Guid.NewGuid().ToString("N") + ".tmp");
                File.WriteAllBytes(probe, new byte[0]);
                File.Delete(probe);
                return true;
            }
            catch { return false; }
        }

        internal static void ResetCache()
        {
            lock (Gate) { cached = null; }
        }

        internal static MediaSettings LoadSettings()
        {
            lock (Gate)
            {
                if (cached != null) return cached.Clone();
                MediaSettings s = new MediaSettings();
                try
                {
                    string p = SettingsPath;
                    if (!File.Exists(p) && File.Exists(p + ".bak")) p = p + ".bak";
                    if (File.Exists(p))
                    {
                        string text = File.ReadAllText(p, Encoding.UTF8);
                        var ser = new JavaScriptSerializer();
                        var loaded = ser.Deserialize<MediaSettings>(text);
                        if (loaded != null) s = loaded;
                    }
                }
                catch { }
                s.Normalize();
                cached = s;
                return s.Clone();
            }
        }

        internal static MediaSettings SaveSettings(MediaSettings incoming)
        {
            if (incoming == null) incoming = new MediaSettings();
            lock (Gate)
            {
                MediaSettings current = cached ?? LoadSettings();
                MediaSettings next = incoming.Clone();
                // 외부 설정 저장 요청이 링 슬롯 인덱스를 덮어써 0으로 초기화하지 않게 보존한다.
                if (next.CaptureRingIndex <= 0 && current.CaptureRingIndex > 0)
                    next.CaptureRingIndex = current.CaptureRingIndex;
                next.Normalize();
                WriteSettingsLocked(next);
                cached = next;
                return next.Clone();
            }
        }

        private static void WriteSettingsLocked(MediaSettings s)
        {
            string p = SettingsPath;
            string tmp = p + ".tmp";
            string json = new JavaScriptSerializer().Serialize(s);
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                byte[] bytes = Encoding.UTF8.GetBytes(json);
                fs.Write(bytes, 0, bytes.Length);
                fs.Flush(true);
            }
            if (File.Exists(p)) File.Replace(tmp, p, p + ".bak");
            else File.Move(tmp, p);
        }

        // ---------------------------------------------------------------- 경로 검증

        internal static bool IsSafeFileName(string kind, string name)
        {
            if (string.IsNullOrEmpty(name) || name.Length > 128) return false;
            if (name.IndexOfAny(new char[] { '/', '\\', ':', '*', '?', '"', '<', '>', '|', '\0' }) >= 0) return false;
            if (name == "." || name == ".." || name.Contains("..")) return false;
            string ext = Path.GetExtension(name).ToLowerInvariant();
            if (kind == "recordings") return ext == ".mp4";
            if (kind == "captures") return ext == ".png" || ext == ".jpg" || ext == ".jpeg";
            return false;
        }

        internal static string ResolveMediaFile(string kind, string name)
        {
            if (!IsSafeFileName(kind, name)) return null;
            string dir = kind == "recordings" ? RecordingsDir : (kind == "captures" ? CapturesDir : null);
            if (dir == null) return null;
            string dirFull = Path.GetFullPath(dir).TrimEnd('\\') + "\\";
            string full = Path.GetFullPath(Path.Combine(dir, name));
            if (!full.StartsWith(dirFull, StringComparison.OrdinalIgnoreCase)) return null;
            if (HasReparsePoint(full, dirFull)) return null;
            return full;
        }

        private static bool HasReparsePoint(string path, string stopAt)
        {
            try
            {
                string cur = path;
                while (!string.IsNullOrEmpty(cur))
                {
                    if ((File.Exists(cur) || Directory.Exists(cur)) &&
                        (File.GetAttributes(cur) & FileAttributes.ReparsePoint) != 0)
                        return true;
                    if (string.Equals(cur.TrimEnd('\\') + "\\", stopAt, StringComparison.OrdinalIgnoreCase)) break;
                    cur = Path.GetDirectoryName(cur);
                }
            }
            catch { return true; }
            return false;
        }

        // ---------------------------------------------------------------- 목록 / 삭제 / 복구

        internal static List<MediaFileItem> ListFiles(string kind, string activeFileName)
        {
            var items = new List<MediaFileItem>();
            string dir = kind == "recordings" ? RecordingsDir : (kind == "captures" ? CapturesDir : null);
            if (dir == null || !Directory.Exists(dir)) return items;

            foreach (string path in Directory.GetFiles(dir))
            {
                string name = Path.GetFileName(path);
                if (!IsSafeFileName(kind, name)) continue;
                try
                {
                    FileInfo fi = new FileInfo(path);
                    items.Add(new MediaFileItem
                    {
                        Name = name,
                        Size = fi.Length,
                        Time = UnixSeconds(fi.LastWriteTimeUtc),
                        Active = !string.IsNullOrEmpty(activeFileName) &&
                                 string.Equals(name, activeFileName, StringComparison.OrdinalIgnoreCase)
                    });
                }
                catch { }
            }

            // 최신 파일이 맨 위에 오도록 정렬한다.
            items.Sort(delegate(MediaFileItem a, MediaFileItem b)
            {
                int cmp = b.Time.CompareTo(a.Time);
                if (cmp != 0) return cmp;
                return string.Compare(b.Name, a.Name, StringComparison.OrdinalIgnoreCase);
            });
            return items;
        }

        internal static void StorageStats(string kind, out int count, out long totalBytes)
        {
            count = 0; totalBytes = 0;
            string dir = kind == "recordings" ? RecordingsDir : (kind == "captures" ? CapturesDir : null);
            if (dir == null || !Directory.Exists(dir)) return;

            foreach (string path in Directory.GetFiles(dir))
            {
                string name = Path.GetFileName(path);
                if (!IsSafeFileName(kind, name)) continue;
                try
                {
                    FileInfo fi = new FileInfo(path);
                    count++;
                    totalBytes += fi.Length;
                }
                catch { }
            }
        }

        internal static bool DeleteFile(string kind, string name, string activeRecordingFile, out string error)
        {
            error = "";
            if (kind == "recordings" && !string.IsNullOrEmpty(activeRecordingFile) &&
                string.Equals(name, activeRecordingFile, StringComparison.OrdinalIgnoreCase))
            {
                error = "현재 녹화 중인 파일은 삭제할 수 없습니다.";
                return false;
            }
            string full = ResolveMediaFile(kind, name);
            if (full == null) { error = "올바르지 않은 파일 이름입니다."; return false; }
            if (!File.Exists(full)) { error = "파일을 찾을 수 없습니다."; return false; }
            try
            {
                File.Delete(full);
                return true;
            }
            catch (Exception ex)
            {
                error = "파일을 삭제하지 못했습니다: " + ex.Message;
                return false;
            }
        }

        internal static int DeleteAll(string kind, string activeRecordingFile)
        {
            int deleted = 0;
            foreach (MediaFileItem item in ListFiles(kind, activeRecordingFile))
            {
                if (item.Active) continue;
                string err;
                if (DeleteFile(kind, item.Name, activeRecordingFile, out err)) deleted++;
            }
            if (kind == "captures")
            {
                lock (Gate)
                {
                    MediaSettings s = cached ?? LoadSettings();
                    if (s.CaptureRingIndex != 0)
                    {
                        s.CaptureRingIndex = 0;
                        WriteSettingsLocked(s);
                        cached = s;
                    }
                }
            }
            return deleted;
        }

        /// <summary>
        /// 비정상 종료(전원 차단/강제 종료) 후 시작 시 정리:
        /// 0바이트 빈 녹화 파일과 남은 임시 파일만 제거하고, 이미 기록된 fMP4 파일은 보존한다.
        /// </summary>
        internal static void RecoverUnfinished()
        {
            try
            {
                string dir = RecordingsDir;
                foreach (string path in Directory.GetFiles(dir))
                {
                    string name = Path.GetFileName(path);
                    if (name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) ||
                        name.EndsWith(".active", StringComparison.OrdinalIgnoreCase))
                    {
                        try { File.Delete(path); } catch { }
                        continue;
                    }
                    if (!IsSafeFileName("recordings", name)) continue;
                    try
                    {
                        FileInfo fi = new FileInfo(path);
                        if (fi.Length == 0) File.Delete(path);
                    }
                    catch { }
                }
                EnforceRecordingQuota(null, 0);
            }
            catch { }
        }

        // ---------------------------------------------------------------- 녹화 용량 정리

        internal static string NewRecordingPath(out string fileName)
        {
            string dir = RecordingsDir;
            string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            fileName = "rec_" + stamp + ".mp4";
            string full = Path.Combine(dir, fileName);
            int seq = 1;
            while (File.Exists(full))
            {
                fileName = "rec_" + stamp + "_" + seq + ".mp4";
                full = Path.Combine(dir, fileName);
                seq++;
            }
            return full;
        }

        internal static long FreeDiskBytes(string directory)
        {
            try
            {
                string root = Path.GetPathRoot(Path.GetFullPath(directory));
                if (string.IsNullOrEmpty(root)) return long.MaxValue;
                DriveInfo drive = new DriveInfo(root);
                return drive.AvailableFreeSpace;
            }
            catch { return long.MaxValue; }
        }

        /// <summary>
        /// 녹화 저장 용량 한도를 점검하고 ring 정책일 때 가장 오래된 녹화 파일부터 삭제한다.
        /// reserveBytes: 새 녹화를 시작하거나 여유를 확보할 때 추가로 비울 바이트.
        /// </summary>
        internal static QuotaResult EnforceRecordingQuota(string activeFileName, long reserveBytes)
        {
            MediaSettings settings = LoadSettings();
            string dir = RecordingsDir;

            if (FreeDiskBytes(dir) < MinFreeDiskBytes)
                return QuotaResult.LowDiskSpace;

            long maxBytes = (long)settings.RecordMaxStorageMB * 1024L * 1024L;
            if (maxBytes <= 0) return QuotaResult.Ok;

            lock (Gate)
            {
                var files = new List<FileInfo>();
                long total = 0;
                foreach (string path in Directory.GetFiles(dir, "*.mp4"))
                {
                    string name = Path.GetFileName(path);
                    if (!IsSafeFileName("recordings", name)) continue;
                    try
                    {
                        FileInfo fi = new FileInfo(path);
                        files.Add(fi);
                        total += fi.Length;
                    }
                    catch { }
                }

                long limit = maxBytes - Math.Max(0, reserveBytes);
                if (limit < 0) limit = 0;
                if (total <= limit) return QuotaResult.Ok;

                if (settings.RecordOverflowPolicy == "stop")
                    return QuotaResult.LimitReached;

                // 오래된 파일부터 삭제한다 (LastWriteTimeUtc -> 파일명 순).
                files.Sort(delegate(FileInfo a, FileInfo b)
                {
                    int cmp = a.LastWriteTimeUtc.CompareTo(b.LastWriteTimeUtc);
                    if (cmp != 0) return cmp;
                    return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
                });

                for (int i = 0; i < files.Count && total > limit; i++)
                {
                    FileInfo fi = files[i];
                    if (!string.IsNullOrEmpty(activeFileName) &&
                        string.Equals(fi.Name, activeFileName, StringComparison.OrdinalIgnoreCase))
                        continue;

                    long len = fi.Length;
                    try
                    {
                        fi.Delete();
                        total -= len;
                    }
                    catch { }
                }

                return total > maxBytes ? QuotaResult.LimitReached : QuotaResult.Ok;
            }
        }

        // ---------------------------------------------------------------- 캡처 저장 및 링/FIFO 정리

        internal static MediaFileItem SaveCapture(byte[] imageBytes, string formatOverride, out int count, out int maxCount, out string policy)
        {
            if (imageBytes == null || imageBytes.Length == 0)
                throw new InvalidOperationException("캡처 이미지 데이터가 비어 있습니다.");

            lock (Gate)
            {
                MediaSettings s = cached ?? LoadSettings();
                s.Normalize();
                string fmt = (formatOverride == "jpg" || formatOverride == "png") ? formatOverride : s.CaptureFormat;
                string ext = fmt == "jpg" ? ".jpg" : ".png";
                string dir = CapturesDir;
                string fileName;

                if (s.CapturePolicy == "ring")
                {
                    int slot = (s.CaptureRingIndex % s.CaptureMaxCount) + 1;
                    s.CaptureRingIndex = slot;
                    WriteSettingsLocked(s);
                    cached = s;

                    int width = Math.Max(3, s.CaptureMaxCount.ToString().Length);
                    string stem = "cap_" + slot.ToString("D" + width);
                    fileName = stem + ext;

                    string full = Path.Combine(dir, fileName);
                    WriteAtomic(full, imageBytes);

                    // 형식이 바뀌었을 때 같은 슬롯의 이전 확장자 파일을 제거한다.
                    string altExt = ext == ".png" ? ".jpg" : ".png";
                    string alt = Path.Combine(dir, stem + altExt);
                    if (File.Exists(alt)) { try { File.Delete(alt); } catch { } }
                }
                else
                {
                    string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss_fff");
                    fileName = "cap_" + stamp + ext;
                    string full = Path.Combine(dir, fileName);
                    int seq = 1;
                    while (File.Exists(full))
                    {
                        fileName = "cap_" + stamp + "_" + seq + ext;
                        full = Path.Combine(dir, fileName);
                        seq++;
                    }
                    WriteAtomic(full, imageBytes);
                }

                EnforceCaptureCountLocked(s, fileName);

                FileInfo saved = new FileInfo(Path.Combine(dir, fileName));
                long totalBytes;
                StorageStats("captures", out count, out totalBytes);
                maxCount = s.CaptureMaxCount;
                policy = s.CapturePolicy;

                return new MediaFileItem
                {
                    Name = saved.Name,
                    Size = saved.Length,
                    Time = UnixSeconds(saved.LastWriteTimeUtc),
                    Active = false
                };
            }
        }

        internal static void EnforceCaptureCount()
        {
            lock (Gate)
            {
                MediaSettings s = cached ?? LoadSettings();
                s.Normalize();
                EnforceCaptureCountLocked(s, null);
            }
        }

        private static void EnforceCaptureCountLocked(MediaSettings s, string keepFileName)
        {
            string dir = CapturesDir;
            var files = new List<FileInfo>();
            foreach (string path in Directory.GetFiles(dir))
            {
                string name = Path.GetFileName(path);
                if (!IsSafeFileName("captures", name)) continue;
                try { files.Add(new FileInfo(path)); }
                catch { }
            }

            if (files.Count <= s.CaptureMaxCount) return;

            // 오래된 파일부터 제거해 설정된 최대 수량을 유지한다.
            files.Sort(delegate(FileInfo a, FileInfo b)
            {
                int cmp = a.LastWriteTimeUtc.CompareTo(b.LastWriteTimeUtc);
                if (cmp != 0) return cmp;
                return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });

            int excess = files.Count - s.CaptureMaxCount;
            for (int i = 0; i < files.Count && excess > 0; i++)
            {
                if (!string.IsNullOrEmpty(keepFileName) &&
                    string.Equals(files[i].Name, keepFileName, StringComparison.OrdinalIgnoreCase))
                    continue;
                try
                {
                    files[i].Delete();
                    excess--;
                }
                catch { }
            }
        }

        private static void WriteAtomic(string destPath, byte[] bytes)
        {
            string tmp = destPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    fs.Write(bytes, 0, bytes.Length);
                    fs.Flush(true);
                }
                if (File.Exists(destPath)) File.Delete(destPath);
                File.Move(tmp, destPath);
            }
            finally
            {
                if (File.Exists(tmp)) { try { File.Delete(tmp); } catch { } }
            }
        }

        internal static long UnixSeconds(DateTime utc)
        {
            long t = (long)(utc - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
            return t < 0 ? 0 : t;
        }
    }
}
