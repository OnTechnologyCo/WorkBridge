// 화면 녹화 및 화면 캡처 컨트롤러.
//
// 전원 차단·비정상 종료 시에도 녹화 마지막 구간까지 재생 가능하도록
// Fragmented MP4 (+frag_keyframe+empty_moov+default_base_moof, -flush_packets 1, 2초 키프레임)를 사용한다.
// 정상 종료·서비스 중지·OS 종료 시에는 FFmpeg 표준입력으로 'q'를 보내 마지막 프레임까지 깔끔히 마무리한다.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace WorkBridge
{
    internal sealed class RecordingRequest
    {
        public int ScreenIndex;
        public int DurationMinutes;
        public bool Continuous;
        public bool SystemAudio;
        public bool Microphone;
        public int Fps;
        public string Quality;
        public int BitrateBps;
    }

    internal interface IRecordingSession : IDisposable
    {
        bool IsRunning { get; }
        string FileName { get; }
        string FilePath { get; }
        string Encoder { get; }
        string AudioNote { get; }
        long CurrentBytes { get; }
        void StopGracefully();
    }

    internal sealed class RecordingSnapshot
    {
        public bool Recording;
        public string File;
        public int ElapsedSec;
        public int RemainingSec;
        public int DurationMin;
        public bool Continuous;
        public int Segment;
        public long CurrentBytes;
        public string Encoder;
        public string AudioNote;
        public string LastCompletedFile;
        public long LastCompletedSize;
        public long LastCompletedAt;
        public string LastNotice;
        public string LastError;
    }

    internal static class ScreenRecorder
    {
        private static readonly object Gate = new object();
        private static readonly object PrepareGate = new object();
        private static string cachedFfmpeg;

        private static IRecordingSession activeSession;
        private static RecordingRequest activeRequest;
        private static Thread supervisor;
        private static volatile bool stopRequested;

        private static DateTime startedUtc;
        private static DateTime segmentStartedUtc;
        private static int segmentCount;
        private static string lastCompletedFile = "";
        private static long lastCompletedSize;
        private static long lastCompletedAt;
        private static string lastNotice = "";
        private static string lastError = "";

        // 테스트용 주입 지점. 운영에서는 기본 구현을 사용한다.
        internal static Func<RecordingRequest, string, string, IRecordingSession> SessionFactory =
            delegate(RecordingRequest req, string fileName, string filePath)
            {
                return FfmpegRecordingSession.Start(req, fileName, filePath);
            };

        internal static Func<string> FfmpegResolver = DefaultResolveFfmpeg;
        internal static Func<int, string, byte[]> CaptureProvider = DefaultCaptureBytes;
        internal static int SupervisorPollMs = 500;
        internal static int QuotaCheckSeconds = 5;
        internal static double DurationUnitSeconds = 60.0;

        internal static bool IsRecording
        {
            get
            {
                lock (Gate)
                {
                    return activeSession != null && activeSession.IsRunning;
                }
            }
        }

        internal static string ActiveFileName
        {
            get
            {
                lock (Gate)
                {
                    return activeSession != null ? activeSession.FileName : "";
                }
            }
        }

        private static string DefaultResolveFfmpeg()
        {
            lock (PrepareGate)
            {
                if (string.IsNullOrEmpty(cachedFfmpeg) || !File.Exists(cachedFfmpeg))
                    cachedFfmpeg = SshHelper.Prepare("video-ffmpeg.exe.gz", "ffmpeg", "video");
                return cachedFfmpeg;
            }
        }

        internal static void Initialize()
        {
            MediaStore.RecoverUnfinished();
        }

        internal static RecordingSnapshot GetSnapshot()
        {
            lock (Gate)
            {
                bool rec = activeSession != null && activeSession.IsRunning;
                int elapsed = 0;
                int remaining = 0;
                if (rec)
                {
                    elapsed = Math.Max(0, (int)(DateTime.UtcNow - segmentStartedUtc).TotalSeconds);
                    if (activeRequest != null && activeRequest.DurationMinutes > 0)
                    {
                        int totalSec = activeRequest.DurationMinutes * 60;
                        remaining = Math.Max(0, totalSec - elapsed);
                    }
                }
                return new RecordingSnapshot
                {
                    Recording = rec,
                    File = rec ? activeSession.FileName : "",
                    ElapsedSec = elapsed,
                    RemainingSec = remaining,
                    DurationMin = rec && activeRequest != null ? activeRequest.DurationMinutes : 0,
                    Continuous = rec && activeRequest != null && activeRequest.Continuous,
                    Segment = rec ? segmentCount : 0,
                    CurrentBytes = rec ? activeSession.CurrentBytes : 0,
                    Encoder = rec ? (activeSession.Encoder ?? "") : "",
                    AudioNote = rec ? (activeSession.AudioNote ?? "") : "",
                    LastCompletedFile = lastCompletedFile ?? "",
                    LastCompletedSize = lastCompletedSize,
                    LastCompletedAt = lastCompletedAt,
                    LastNotice = lastNotice ?? "",
                    LastError = lastError ?? ""
                };
            }
        }

        internal static bool Start(int screenIndex, MediaSettings settingsOverride, out string error)
        {
            error = "";
            MediaSettings settings = settingsOverride != null ? settingsOverride.Clone() : MediaStore.LoadSettings();
            settings.Normalize();

            lock (Gate)
            {
                if (activeSession != null && activeSession.IsRunning)
                {
                    error = "이미 화면 녹화가 진행 중입니다.";
                    return false;
                }
            }

            // 새 녹화를 시작하기 전에 여유 공간과 저장 용량 한도를 점검·정리한다.
            QuotaResult qr = MediaStore.EnforceRecordingQuota(null, 8L * 1024 * 1024);
            if (qr == QuotaResult.LowDiskSpace)
            {
                error = "디스크 여유 공간이 200MB 미만이라 녹화를 시작할 수 없습니다.";
                lock (Gate) { lastError = error; }
                return false;
            }
            if (qr == QuotaResult.LimitReached)
            {
                error = "최대 녹화 저장 용량에 도달했습니다. 오래된 녹화를 삭제하거나 용량 한도를 늘려 주세요.";
                lock (Gate) { lastError = error; }
                return false;
            }

            RecordingRequest req = new RecordingRequest
            {
                ScreenIndex = Math.Max(0, screenIndex),
                DurationMinutes = settings.RecordDurationMinutes,
                Continuous = settings.RecordContinuous && settings.RecordDurationMinutes > 0,
                SystemAudio = settings.RecordSystemAudio,
                Microphone = settings.RecordMicrophone,
                Fps = settings.RecordFps,
                Quality = settings.RecordQuality,
                BitrateBps = settings.VideoBitrateBps()
            };

            string fileName;
            string filePath = MediaStore.NewRecordingPath(out fileName);

            IRecordingSession session;
            try
            {
                session = SessionFactory(req, fileName, filePath);
            }
            catch (Exception ex)
            {
                error = ex.Message;
                lock (Gate) { lastError = error; }
                TryDeleteEmpty(filePath);
                return false;
            }

            if (session == null || !session.IsRunning)
            {
                error = "화면 녹화기를 시작하지 못했습니다.";
                if (session != null) { try { session.Dispose(); } catch { } }
                TryDeleteEmpty(filePath);
                lock (Gate) { lastError = error; }
                return false;
            }

            lock (Gate)
            {
                activeSession = session;
                activeRequest = req;
                stopRequested = false;
                startedUtc = DateTime.UtcNow;
                segmentStartedUtc = startedUtc;
                segmentCount = 1;
                lastError = "";
                lastNotice = "";

                supervisor = new Thread(SuperviseLoop);
                supervisor.IsBackground = true;
                supervisor.Name = "WorkBridge.RecorderSupervisor";
                supervisor.Start();
            }

            try
            {
                SvcLog.Write("화면 녹화 시작: " + fileName + " (" + session.Encoder +
                    (string.IsNullOrEmpty(session.AudioNote) ? "" : ", " + session.AudioNote) + ")");
            }
            catch { }
            return true;
        }

        internal static bool Stop(out string completedFile, out long completedSize, out string error)
        {
            completedFile = "";
            completedSize = 0;
            error = "";

            IRecordingSession session;
            Thread sup;
            lock (Gate)
            {
                if (activeSession == null)
                {
                    error = "진행 중인 녹화가 없습니다.";
                    return false;
                }
                stopRequested = true;
                session = activeSession;
                sup = supervisor;
            }

            FinalizeSession(session, "녹화를 중지하고 저장했습니다.");

            lock (Gate)
            {
                if (activeSession == session)
                {
                    activeSession = null;
                    activeRequest = null;
                }
                completedFile = lastCompletedFile;
                completedSize = lastCompletedSize;
            }

            if (sup != null && sup != Thread.CurrentThread)
            {
                try { sup.Join(2000); } catch { }
            }

            MediaStore.EnforceRecordingQuota(null, 0);
            return true;
        }

        internal static void StopAllGracefully()
        {
            try
            {
                string f, err; long sz;
                Stop(out f, out sz, out err);
            }
            catch { }
        }

        private static void SuperviseLoop()
        {
            DateTime lastQuotaCheck = DateTime.UtcNow;
            int rapidFailCount = 0;

            while (!stopRequested)
            {
                Thread.Sleep(Math.Max(50, SupervisorPollMs));
                if (stopRequested) break;

                IRecordingSession session;
                RecordingRequest req;
                DateTime segStart;
                lock (Gate)
                {
                    session = activeSession;
                    req = activeRequest;
                    segStart = segmentStartedUtc;
                }
                if (session == null || req == null) break;

                // 1) FFmpeg 프로세스가 예기치 않게 종료되었는지 확인 (화면 드라이버 재설정 등)
                if (!session.IsRunning)
                {
                    FinalizeSession(session, "녹화 세션이 중단되어 마지막 구간까지 저장했습니다.");
                    bool shouldRecover = false;
                    int remainingMinutes = req.DurationMinutes;

                    if (!stopRequested && rapidFailCount < 3)
                    {
                        if (req.Continuous)
                        {
                            shouldRecover = true;
                        }
                        else if (req.DurationMinutes > 0)
                        {
                            double leftSec = req.DurationMinutes * 60.0 - (DateTime.UtcNow - startedUtc).TotalSeconds;
                            if (leftSec >= 10)
                            {
                                shouldRecover = true;
                                remainingMinutes = Math.Max(1, (int)Math.Ceiling(leftSec / 60.0));
                            }
                        }
                    }

                    if (!shouldRecover)
                    {
                        lock (Gate)
                        {
                            if (activeSession == session) { activeSession = null; activeRequest = null; }
                            if (string.IsNullOrEmpty(lastError)) lastError = "녹화 중 예기치 않은 중단이 발생해 지금까지의 영상을 저장했습니다.";
                        }
                        MediaStore.EnforceRecordingQuota(null, 0);
                        break;
                    }

                    rapidFailCount++;
                    Thread.Sleep(500);
                    if (stopRequested) break;
                    if (!RotateSegment(session, req, remainingMinutes, "화면 전환/오류 복구 후 녹화를 이어갑니다.")) break;
                    continue;
                }

                // 정상적으로 15초 이상 녹화가 이어지면 연속 실패 카운터를 초기화한다.
                if (rapidFailCount > 0 && (DateTime.UtcNow - segStart).TotalSeconds >= 15)
                    rapidFailCount = 0;

                // 2) 설정 시간 도달 여부 확인
                if (req.DurationMinutes > 0)
                {
                    double elapsedSec = (DateTime.UtcNow - segStart).TotalSeconds;
                    if (elapsedSec >= req.DurationMinutes * DurationUnitSeconds)
                    {
                        if (req.Continuous)
                        {
                            FinalizeSession(session, "구간 녹화 저장 후 다음 녹화를 시작합니다.");
                            MediaStore.EnforceRecordingQuota(null, 8L * 1024 * 1024);
                            if (stopRequested) break;
                            if (!RotateSegment(session, req, req.DurationMinutes, "")) break;
                            lastQuotaCheck = DateTime.UtcNow;
                            continue;
                        }
                        else
                        {
                            FinalizeSession(session, "설정 시간 녹화가 완료되어 저장되었습니다.");
                            lock (Gate)
                            {
                                if (activeSession == session) { activeSession = null; activeRequest = null; }
                            }
                            MediaStore.EnforceRecordingQuota(null, 0);
                            break;
                        }
                    }
                }

                // 3) 주기적 저장 용량 및 디스크 여유 공간 점검
                if ((DateTime.UtcNow - lastQuotaCheck).TotalSeconds >= QuotaCheckSeconds)
                {
                    lastQuotaCheck = DateTime.UtcNow;
                    QuotaResult qr = MediaStore.EnforceRecordingQuota(session.FileName, 0);
                    if (qr == QuotaResult.LowDiskSpace)
                    {
                        FinalizeSession(session, "디스크 여유 공간이 부족하여 녹화를 안전하게 저장하고 중지했습니다.");
                        lock (Gate)
                        {
                            if (activeSession == session) { activeSession = null; activeRequest = null; }
                        }
                        break;
                    }
                    if (qr == QuotaResult.LimitReached)
                    {
                        FinalizeSession(session, "최대 녹화 용량에 도달하여 녹화를 안전하게 저장하고 중지했습니다.");
                        lock (Gate)
                        {
                            if (activeSession == session) { activeSession = null; activeRequest = null; }
                        }
                        break;
                    }
                }
            }
        }

        private static bool RotateSegment(IRecordingSession prevSession, RecordingRequest req, int durationMinutes, string notice)
        {
            QuotaResult qr = MediaStore.EnforceRecordingQuota(null, 8L * 1024 * 1024);
            if (qr != QuotaResult.Ok)
            {
                lock (Gate)
                {
                    if (activeSession == prevSession) { activeSession = null; activeRequest = null; }
                    lastNotice = qr == QuotaResult.LowDiskSpace
                        ? "디스크 여유 공간이 부족하여 녹화를 중지했습니다."
                        : "최대 녹화 용량에 도달하여 녹화를 중지했습니다.";
                }
                return false;
            }

            string nextName;
            string nextPath = MediaStore.NewRecordingPath(out nextName);
            RecordingRequest nextReq = new RecordingRequest
            {
                ScreenIndex = req.ScreenIndex,
                DurationMinutes = durationMinutes,
                Continuous = req.Continuous,
                SystemAudio = req.SystemAudio,
                Microphone = req.Microphone,
                Fps = req.Fps,
                Quality = req.Quality,
                BitrateBps = req.BitrateBps
            };

            try
            {
                IRecordingSession next = SessionFactory(nextReq, nextName, nextPath);
                if (next == null || !next.IsRunning)
                    throw new IOException("다음 구간 녹화를 시작하지 못했습니다.");

                lock (Gate)
                {
                    if (stopRequested)
                    {
                        try { next.StopGracefully(); next.Dispose(); } catch { }
                        TryDeleteEmpty(nextPath);
                        return false;
                    }
                    activeSession = next;
                    activeRequest = nextReq;
                    segmentStartedUtc = DateTime.UtcNow;
                    segmentCount++;
                    if (!string.IsNullOrEmpty(notice)) lastNotice = notice;
                }
                try { SvcLog.Write("화면 녹화 구간 전환: " + nextName); } catch { }
                return true;
            }
            catch (Exception ex)
            {
                TryDeleteEmpty(nextPath);
                lock (Gate)
                {
                    if (activeSession == prevSession) { activeSession = null; activeRequest = null; }
                    lastError = ex.Message;
                }
                return false;
            }
        }

        private static void FinalizeSession(IRecordingSession session, string notice)
        {
            if (session == null) return;
            try { session.StopGracefully(); } catch { }
            try { session.Dispose(); } catch { }

            string savedName = "";
            long savedSize = 0;
            try
            {
                if (!string.IsNullOrEmpty(session.FilePath) && File.Exists(session.FilePath))
                {
                    FileInfo fi = new FileInfo(session.FilePath);
                    if (fi.Length > 0)
                    {
                        savedName = session.FileName;
                        savedSize = fi.Length;
                    }
                    else
                    {
                        fi.Delete();
                    }
                }
            }
            catch { }

            lock (Gate)
            {
                if (!string.IsNullOrEmpty(savedName))
                {
                    lastCompletedFile = savedName;
                    lastCompletedSize = savedSize;
                    lastCompletedAt = MediaStore.UnixSeconds(DateTime.UtcNow);
                }
                if (!string.IsNullOrEmpty(notice)) lastNotice = notice;
            }

            if (!string.IsNullOrEmpty(savedName))
            {
                try { SvcLog.Write("화면 녹화 저장 완료: " + savedName + " (" + savedSize + " bytes)"); } catch { }
            }
        }

        private static void TryDeleteEmpty(string path)
        {
            try
            {
                if (!string.IsNullOrEmpty(path) && File.Exists(path) && new FileInfo(path).Length == 0)
                    File.Delete(path);
            }
            catch { }
        }

        // ---------------------------------------------------------------- 화면 캡처 (스크린샷)

        internal static MediaFileItem CaptureScreen(int screenIndex, string formatOverride, out int count, out int maxCount, out string policy)
        {
            MediaSettings settings = MediaStore.LoadSettings();
            string fmt = (formatOverride == "jpg" || formatOverride == "png") ? formatOverride : settings.CaptureFormat;
            byte[] imageBytes = CaptureProvider(screenIndex, fmt);
            MediaFileItem item = MediaStore.SaveCapture(imageBytes, fmt, out count, out maxCount, out policy);
            try { SvcLog.Write("화면 캡처 저장: " + item.Name + " (" + count + "/" + maxCount + ")"); } catch { }
            return item;
        }

        private static byte[] DefaultCaptureBytes(int screenIndex, string format)
        {
            try { Desktops.Sync(); } catch { }
            Screen[] all = Screen.AllScreens;
            Rectangle bounds = all.Length == 0
                ? new Rectangle(0, 0, 1024, 768)
                : all[Math.Max(0, Math.Min(all.Length - 1, screenIndex))].Bounds;

            using (var bmp = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format24bppRgb))
            using (var g = Graphics.FromImage(bmp))
            {
                g.CopyFromScreen(bounds.Location, Point.Empty, bounds.Size, CopyPixelOperation.SourceCopy);
                using (var ms = new MemoryStream())
                {
                    if (format == "jpg")
                    {
                        ImageCodecInfo codec = FindJpegCodec();
                        if (codec != null)
                        {
                            using (var ep = new EncoderParameters(1))
                            {
                                ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 90L);
                                bmp.Save(ms, codec, ep);
                            }
                        }
                        else bmp.Save(ms, ImageFormat.Jpeg);
                    }
                    else
                    {
                        bmp.Save(ms, ImageFormat.Png);
                    }
                    return ms.ToArray();
                }
            }
        }

        private static ImageCodecInfo FindJpegCodec()
        {
            foreach (ImageCodecInfo c in ImageCodecInfo.GetImageEncoders())
                if (c.FormatID == ImageFormat.Jpeg.Guid) return c;
            return null;
        }

        // ---------------------------------------------------------------- FFmpeg 기반 실제 녹화 세션

        internal sealed class EncoderCandidate
        {
            public bool Dda;
            public string Codec;
            public string Label;
        }

        internal sealed class FfmpegRecordingSession : IRecordingSession
        {
            private readonly object gate = new object();
            private Process process;
            private Interop.ProcessJob job;
            private AudioCaptureMixer audio;
            private int stopped;

            public string FileName { get; private set; }
            public string FilePath { get; private set; }
            public string Encoder { get; private set; }
            public string AudioNote { get; private set; }

            public bool IsRunning
            {
                get
                {
                    lock (gate)
                    {
                        if (stopped != 0 || process == null) return false;
                        try { return !process.HasExited; }
                        catch { return false; }
                    }
                }
            }

            public long CurrentBytes
            {
                get
                {
                    try { return File.Exists(FilePath) ? new FileInfo(FilePath).Length : 0; }
                    catch { return 0; }
                }
            }

            internal static FfmpegRecordingSession Start(RecordingRequest req, string fileName, string filePath)
            {
                string ffmpeg = FfmpegResolver();
                if (string.IsNullOrEmpty(ffmpeg) || !File.Exists(ffmpeg))
                    throw new IOException("내장 녹화 인코더(FFmpeg)를 찾을 수 없습니다.");

                Screen[] all = Screen.AllScreens;
                Rectangle bounds = all.Length == 0
                    ? new Rectangle(0, 0, 1280, 720)
                    : all[Math.Max(0, Math.Min(all.Length - 1, req.ScreenIndex))].Bounds;

                int w = Math.Max(16, bounds.Width & ~1);
                int h = Math.Max(16, bounds.Height & ~1);

                int adapter = -1, output = -1;
                try { DesktopDup.FindOutput(bounds, out adapter, out output); }
                catch { adapter = -1; output = -1; }

                var candidates = BuildCandidates(adapter, output);
                string lastErr = "";

                foreach (EncoderCandidate cand in candidates)
                {
                    AudioCaptureMixer mixer = null;
                    Process p = null;
                    Interop.ProcessJob pjob = null;
                    StringBuilder stderr = new StringBuilder();
                    try
                    {
                        string audioNote = "";
                        if (req.SystemAudio || req.Microphone)
                            mixer = AudioCaptureMixer.TryCreate(req.SystemAudio, req.Microphone, out audioNote);

                        string args = BuildArgs(cand, bounds.X, bounds.Y, w, h, adapter, output, req, mixer, filePath);
                        var psi = new ProcessStartInfo(ffmpeg, args)
                        {
                            UseShellExecute = false,
                            CreateNoWindow = true,
                            RedirectStandardInput = true,
                            RedirectStandardOutput = true,
                            RedirectStandardError = true
                        };

                        p = new Process { StartInfo = psi };
                        p.OutputDataReceived += delegate { };
                        p.ErrorDataReceived += delegate(object sender, DataReceivedEventArgs e)
                        {
                            if (!string.IsNullOrEmpty(e.Data) && stderr.Length < 1024)
                                stderr.AppendLine(e.Data);
                        };
                        p.Start();
                        pjob = new Interop.ProcessJob(p);
                        p.BeginOutputReadLine();
                        p.BeginErrorReadLine();

                        // 인코더가 실제로 기동해 녹화를 시작하는지 최대 2.5초 확인한다.
                        bool alive = true;
                        for (int i = 0; i < 25; i++)
                        {
                            if (p.HasExited) { alive = false; break; }
                            if (File.Exists(filePath) && new FileInfo(filePath).Length > 0) break;
                            Thread.Sleep(100);
                        }

                        if (!alive || p.HasExited)
                        {
                            lastErr = stderr.ToString().Trim();
                            CleanupFailed(p, pjob, mixer, filePath);
                            continue;
                        }

                        return new FfmpegRecordingSession
                        {
                            process = p,
                            job = pjob,
                            audio = mixer,
                            FileName = fileName,
                            FilePath = filePath,
                            Encoder = cand.Label,
                            AudioNote = audioNote
                        };
                    }
                    catch (Exception ex)
                    {
                        lastErr = ex.Message;
                        CleanupFailed(p, pjob, mixer, filePath);
                    }
                }

                throw new IOException("화면 녹화 인코더를 시작하지 못했습니다." +
                    (string.IsNullOrEmpty(lastErr) ? "" : " (" + FirstLine(lastErr) + ")"));
            }

            private static List<EncoderCandidate> BuildCandidates(int adapter, int output)
            {
                var list = new List<EncoderCandidate>();
                if (adapter >= 0 && output >= 0)
                {
                    list.Add(new EncoderCandidate { Dda = true, Codec = "h264_nvenc", Label = "NVENC / DXGI" });
                    list.Add(new EncoderCandidate { Dda = true, Codec = "h264_amf", Label = "AMF / DXGI" });
                    list.Add(new EncoderCandidate { Dda = true, Codec = "h264_qsv", Label = "QSV / DXGI" });
                }
                list.Add(new EncoderCandidate { Dda = false, Codec = "h264_nvenc", Label = "NVENC / GDI" });
                list.Add(new EncoderCandidate { Dda = false, Codec = "h264_amf", Label = "AMF / GDI" });
                list.Add(new EncoderCandidate { Dda = false, Codec = "h264_qsv", Label = "QSV / GDI" });
                list.Add(new EncoderCandidate { Dda = false, Codec = "h264_mf", Label = "MediaFoundation / GDI" });
                list.Add(new EncoderCandidate { Dda = false, Codec = "libopenh264", Label = "OpenH264 CPU / GDI" });
                return list;
            }

            internal static string BuildArgs(EncoderCandidate cand, int x, int y, int w, int h, int adapter, int output, RecordingRequest req, AudioCaptureMixer mixer, string filePath)
            {
                int fps = Math.Max(10, Math.Min(30, req.Fps));
                int gop = fps * 2; // 2초마다 키프레임 + fMP4 조각 플러시 -> 전원 차단 시에도 직전 2초까지 보존
                int bitrate = Math.Max(500000, Math.Min(12000000, req.BitrateBps));

                StringBuilder sb = new StringBuilder();
                sb.Append("-hide_banner -loglevel error ");

                if (cand.Dda)
                {
                    sb.AppendFormat("-init_hw_device d3d11va=cap:{0} -filter_hw_device cap -f lavfi -i \"ddagrab=output_idx={1}:framerate={2}:draw_mouse=1:dup_frames=1\" ",
                        adapter, output, fps);
                }
                else
                {
                    sb.AppendFormat("-f gdigrab -framerate {0} -draw_mouse 1 -offset_x {1} -offset_y {2} -video_size {3}x{4} -i desktop ",
                        fps, x, y, w, h);
                }

                if (mixer != null && mixer.HasAudio)
                {
                    sb.AppendFormat("-thread_queue_size 1024 -f s16le -ar {0} -ac {1} -i \"{2}\" ",
                        AudioCaptureMixer.OutputSampleRate, AudioCaptureMixer.OutputChannels, mixer.PipePath);
                }

                if (cand.Dda)
                    sb.AppendFormat("-vf \"hwdownload,format=bgra,scale={0}:{1}:flags=fast_bilinear,format=yuv420p\" ", w, h);
                else
                    sb.Append("-vf format=yuv420p ");

                if (mixer != null && mixer.HasAudio)
                    sb.Append("-map 0:v:0 -map 1:a:0 -c:a aac -b:a 128k ");
                else
                    sb.Append("-an ");

                sb.AppendFormat("-c:v {0} -b:v {1} -maxrate {1} -bufsize {2} -g {3} ", cand.Codec, bitrate, bitrate / 2, gop);

                if (cand.Codec == "h264_nvenc") sb.Append("-preset p4 ");
                else if (cand.Codec == "h264_amf") sb.Append("-quality balanced ");
                else if (cand.Codec == "h264_qsv") sb.Append("-preset veryfast ");

                // Fragmented MP4: 매 키프레임마다 독립 재생 가능한 조각을 디스크에 바로 내려쓴다.
                sb.Append("-f mp4 -movflags +frag_keyframe+empty_moov+default_base_moof -flush_packets 1 -y \"");
                sb.Append(filePath.Replace("\"", "\\\""));
                sb.Append('"');
                return sb.ToString();
            }

            private static void CleanupFailed(Process p, Interop.ProcessJob pjob, AudioCaptureMixer mixer, string filePath)
            {
                try { if (mixer != null) mixer.Dispose(); } catch { }
                try { if (pjob != null) pjob.Dispose(); } catch { }
                try { if (p != null) { if (!p.HasExited) p.Kill(); p.Dispose(); } } catch { }
                TryDeleteEmpty(filePath);
            }

            private static string FirstLine(string s)
            {
                if (string.IsNullOrEmpty(s)) return "";
                int nl = s.IndexOfAny(new char[] { '\r', '\n' });
                return nl > 0 ? s.Substring(0, nl) : s;
            }

            public void StopGracefully()
            {
                if (Interlocked.Exchange(ref stopped, 1) != 0) return;

                Process p;
                AudioCaptureMixer mixer;
                lock (gate) { p = process; mixer = audio; }

                // 먼저 FFmpeg 표준입력에 'q'를 보내 마지막 프레임을 디스크에 깔끔히 기록하게 한다.
                if (p != null)
                {
                    try
                    {
                        if (!p.HasExited)
                        {
                            p.StandardInput.Write("q\n");
                            p.StandardInput.Flush();
                        }
                    }
                    catch { }
                }

                // 오디오 파이프를 닫아 EOF 를 전달한다.
                if (mixer != null)
                {
                    try { mixer.Dispose(); } catch { }
                }

                if (p != null)
                {
                    try
                    {
                        if (!p.HasExited && !p.WaitForExit(3500))
                            p.Kill();
                    }
                    catch { }
                }
            }

            public void Dispose()
            {
                StopGracefully();
                lock (gate)
                {
                    if (audio != null) { try { audio.Dispose(); } catch { } audio = null; }
                    if (job != null) { try { job.Dispose(); } catch { } job = null; }
                    if (process != null)
                    {
                        try { if (!process.HasExited) process.Kill(); } catch { }
                        try { process.Dispose(); } catch { }
                        process = null;
                    }
                }
            }
        }
    }
}
