// Windows Core Audio (WASAPI) 시스템 소리(Loopback) + 마이크 캡처 및 실시간 48kHz 스테레오 PCM 믹서.
//
// 외부 DLL 없이 순수 COM interop 만으로 동작한다.
// WASAPI 루프백은 재생 중인 소리가 없으면 패킷을 내지 않는다.
// FFmpeg 에 직접 연결하면 무음 구간에서 파이프가 멈춰 영상까지 정지할 수 있으므로,
// 일정한 20ms 클럭으로 48kHz 스테레오 s16le PCM 을 Named Pipe 로 연속 공급한다.
// 장치가 없거나 중간에 빠져도 무음으로 이어 가며 녹화가 깨지지 않는다.
using System;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Threading;

namespace WorkBridge
{
    internal sealed class AudioCaptureMixer : IDisposable
    {
        internal const int OutputSampleRate = 48000;
        internal const int OutputChannels = 2;
        private const int ChunkMs = 20;
        private const int ChunkFrames = OutputSampleRate * ChunkMs / 1000; // 960 frames

        private static readonly Guid ClsidMMDeviceEnumerator = new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E");
        private static readonly Guid IidIAudioClient = new Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2");
        private static readonly Guid IidIAudioCaptureClient = new Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317");
        private static readonly Guid SubtypeIeeeFloat = new Guid("00000003-0000-0010-8000-00aa00389b71");
        private static readonly Guid SubtypePcm = new Guid("00000001-0000-0010-8000-00aa00389b71");

        private const int EDataFlowRender = 0;
        private const int EDataFlowCapture = 1;
        private const int ERoleConsole = 0;
        private const int AudClntShareModeShared = 0;
        private const uint AudClntStreamFlagsLoopback = 0x00020000;
        private const uint AudClntBufferFlagsSilent = 0x00000002;
        private const uint ClsCtxAll = 23;

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(int dataFlow, uint stateMask, out IntPtr devices);
            [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice endpoint);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid iid, uint clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
        }

        [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioClient
        {
            [PreserveSig] int Initialize(int shareMode, uint streamFlags, long bufferDuration, long periodicity, IntPtr format, IntPtr sessionGuid);
            [PreserveSig] int GetBufferSize(out uint numBufferFrames);
            [PreserveSig] int GetStreamLatency(out long latency);
            [PreserveSig] int GetCurrentPadding(out uint numPaddingFrames);
            [PreserveSig] int IsFormatSupported(int shareMode, IntPtr format, out IntPtr closestMatch);
            [PreserveSig] int GetMixFormat(out IntPtr deviceFormat);
            [PreserveSig] int GetDevicePeriod(out long defaultPeriod, out long minPeriod);
            [PreserveSig] int Start();
            [PreserveSig] int Stop();
            [PreserveSig] int Reset();
            [PreserveSig] int SetEventHandle(IntPtr eventHandle);
            [PreserveSig] int GetService(ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
        }

        [ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioCaptureClient
        {
            [PreserveSig] int GetBuffer(out IntPtr data, out uint numFramesToRead, out uint flags, out ulong devicePosition, out ulong qpcPosition);
            [PreserveSig] int ReleaseBuffer(uint numFramesRead);
            [PreserveSig] int GetNextPacketSize(out uint numFramesInNextPacket);
        }

        private sealed class FloatRingBuffer
        {
            private readonly float[] data;
            private readonly object gate = new object();
            private int readPos;
            private int writePos;
            private int count;

            internal FloatRingBuffer(int capacityFloats)
            {
                data = new float[capacityFloats];
            }

            internal void Write(float[] samples, int offset, int length)
            {
                if (length <= 0) return;
                lock (gate)
                {
                    int cap = data.Length;
                    // 버퍼가 가득 차면 오래된 샘플을 버려 지연을 일정하게 유지한다.
                    if (length >= cap)
                    {
                        offset += length - cap;
                        length = cap;
                        readPos = 0; writePos = 0; count = 0;
                    }
                    else if (count + length > cap)
                    {
                        int drop = (count + length) - cap;
                        // 스테레오 쌍(2 float) 정렬 유지
                        if ((drop & 1) != 0 && drop < count) drop++;
                        readPos = (readPos + drop) % cap;
                        count -= drop;
                    }
                    for (int i = 0; i < length; i++)
                    {
                        data[writePos] = samples[offset + i];
                        writePos++;
                        if (writePos == cap) writePos = 0;
                    }
                    count += length;
                }
            }

            internal int ReadAdd(float[] dest, int length)
            {
                lock (gate)
                {
                    int take = Math.Min(length, count);
                    // 스테레오 쌍 정렬
                    take &= ~1;
                    int cap = data.Length;
                    for (int i = 0; i < take; i++)
                    {
                        dest[i] += data[readPos];
                        readPos++;
                        if (readPos == cap) readPos = 0;
                    }
                    count -= take;
                    return take;
                }
            }
        }

        private sealed class WasapiSource
        {
            private readonly bool loopback;
            private readonly FloatRingBuffer ring = new FloatRingBuffer(OutputSampleRate * OutputChannels / 2); // 500ms
            private Thread thread;
            private volatile bool stop;
            internal volatile bool Active;
            internal volatile string Error = "";

            internal WasapiSource(bool isLoopback) { loopback = isLoopback; }

            internal bool ProbeAndStart()
            {
                ManualResetEvent ready = new ManualResetEvent(false);
                bool started = false;
                thread = new Thread(delegate() { Run(ready, delegate(bool ok) { started = ok; }); });
                thread.IsBackground = true;
                thread.Name = loopback ? "WorkBridge.WasapiLoopback" : "WorkBridge.WasapiMic";
                thread.SetApartmentState(ApartmentState.MTA);
                thread.Start();
                ready.WaitOne(2000);
                ready.Dispose();
                return started;
            }

            internal int MixInto(float[] dest, int length)
            {
                return ring.ReadAdd(dest, length);
            }

            internal void Stop()
            {
                stop = true;
                if (thread != null) { try { thread.Join(800); } catch { } thread = null; }
            }

            private void Run(ManualResetEvent ready, Action<bool> setStarted)
            {
                bool signaled = false;
                while (!stop)
                {
                    IMMDeviceEnumerator enumerator = null;
                    IMMDevice device = null;
                    IAudioClient client = null;
                    IAudioCaptureClient capture = null;
                    IntPtr fmtPtr = IntPtr.Zero;
                    bool clientStarted = false;
                    try
                    {
                        Type enumType = Type.GetTypeFromCLSID(ClsidMMDeviceEnumerator, true);
                        enumerator = (IMMDeviceEnumerator)Activator.CreateInstance(enumType);
                        int flow = loopback ? EDataFlowRender : EDataFlowCapture;
                        int hr = enumerator.GetDefaultAudioEndpoint(flow, ERoleConsole, out device);
                        if (hr < 0 || device == null)
                        {
                            Error = loopback ? "시스템 오디오 장치를 찾지 못했습니다." : "마이크 장치를 찾지 못했습니다.";
                            if (!signaled) { signaled = true; setStarted(false); ready.Set(); return; }
                            Thread.Sleep(1500);
                            continue;
                        }

                        Guid iidClient = IidIAudioClient;
                        object clientObj;
                        hr = device.Activate(ref iidClient, ClsCtxAll, IntPtr.Zero, out clientObj);
                        if (hr < 0 || clientObj == null) throw new COMException("IAudioClient 활성화 실패", hr);
                        client = (IAudioClient)clientObj;

                        hr = client.GetMixFormat(out fmtPtr);
                        if (hr < 0 || fmtPtr == IntPtr.Zero) throw new COMException("GetMixFormat 실패", hr);

                        int channels, sampleRate, bitsPerSample, blockAlign;
                        bool isFloat;
                        ParseWaveFormat(fmtPtr, out channels, out sampleRate, out bitsPerSample, out blockAlign, out isFloat);
                        if (channels <= 0 || sampleRate <= 0 || blockAlign <= 0)
                            throw new InvalidOperationException("지원하지 않는 오디오 형식입니다.");

                        uint streamFlags = loopback ? AudClntStreamFlagsLoopback : 0u;
                        long bufferDuration = 2000000; // 200ms in 100ns units
                        hr = client.Initialize(AudClntShareModeShared, streamFlags, bufferDuration, 0, fmtPtr, IntPtr.Zero);
                        if (hr < 0) throw new COMException("IAudioClient.Initialize 실패", hr);

                        Guid iidCap = IidIAudioCaptureClient;
                        object capObj;
                        hr = client.GetService(ref iidCap, out capObj);
                        if (hr < 0 || capObj == null) throw new COMException("IAudioCaptureClient 획득 실패", hr);
                        capture = (IAudioCaptureClient)capObj;

                        hr = client.Start();
                        if (hr < 0) throw new COMException("IAudioClient.Start 실패", hr);
                        clientStarted = true;
                        Active = true;
                        Error = "";

                        if (!signaled) { signaled = true; setStarted(true); ready.Set(); }

                        float[] outBuf = new float[8192];
                        while (!stop)
                        {
                            uint packetFrames;
                            hr = capture.GetNextPacketSize(out packetFrames);
                            if (hr < 0) break; // 장치 변경/제거 시 재연결 루프로 이동
                            if (packetFrames == 0)
                            {
                                Thread.Sleep(5);
                                continue;
                            }

                            while (packetFrames > 0 && !stop)
                            {
                                IntPtr dataPtr;
                                uint framesRead, flags;
                                ulong devPos, qpcPos;
                                hr = capture.GetBuffer(out dataPtr, out framesRead, out flags, out devPos, out qpcPos);
                                if (hr < 0) { packetFrames = 0; break; }
                                try
                                {
                                    if (framesRead > 0)
                                    {
                                        bool silent = (flags & AudClntBufferFlagsSilent) != 0 || dataPtr == IntPtr.Zero;
                                        int produced = ConvertAndResample(dataPtr, (int)framesRead, channels, sampleRate, bitsPerSample, blockAlign, isFloat, silent, ref outBuf);
                                        if (produced > 0) ring.Write(outBuf, 0, produced);
                                    }
                                }
                                finally
                                {
                                    capture.ReleaseBuffer(framesRead);
                                }
                                hr = capture.GetNextPacketSize(out packetFrames);
                                if (hr < 0) break;
                            }
                            if (hr < 0) break;
                        }
                    }
                    catch (Exception ex)
                    {
                        Error = (loopback ? "시스템 소리: " : "마이크: ") + ex.Message;
                        if (!signaled) { signaled = true; setStarted(false); ready.Set(); return; }
                    }
                    finally
                    {
                        Active = false;
                        if (clientStarted && client != null) { try { client.Stop(); } catch { } }
                        if (fmtPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(fmtPtr);
                        if (capture != null) { try { Marshal.ReleaseComObject(capture); } catch { } }
                        if (client != null) { try { Marshal.ReleaseComObject(client); } catch { } }
                        if (device != null) { try { Marshal.ReleaseComObject(device); } catch { } }
                        if (enumerator != null) { try { Marshal.ReleaseComObject(enumerator); } catch { } }
                    }
                    if (!stop) Thread.Sleep(1000);
                }
            }

            private static void ParseWaveFormat(IntPtr ptr, out int channels, out int sampleRate, out int bitsPerSample, out int blockAlign, out bool isFloat)
            {
                ushort tag = (ushort)Marshal.ReadInt16(ptr, 0);
                channels = (ushort)Marshal.ReadInt16(ptr, 2);
                sampleRate = Marshal.ReadInt32(ptr, 4);
                blockAlign = (ushort)Marshal.ReadInt16(ptr, 12);
                bitsPerSample = (ushort)Marshal.ReadInt16(ptr, 14);
                ushort cbSize = (ushort)Marshal.ReadInt16(ptr, 16);

                if (tag == 3) { isFloat = true; return; }
                if (tag == 1) { isFloat = false; return; }
                if (tag == 0xFFFE && cbSize >= 22)
                {
                    byte[] g = new byte[16];
                    Marshal.Copy(new IntPtr(ptr.ToInt64() + 24), g, 0, 16);
                    Guid sub = new Guid(g);
                    if (sub == SubtypeIeeeFloat) { isFloat = true; return; }
                    if (sub == SubtypePcm) { isFloat = false; return; }
                }
                isFloat = (bitsPerSample == 32);
            }

            private static int ConvertAndResample(IntPtr dataPtr, int inFrames, int channels, int inRate, int bitsPerSample, int blockAlign, bool isFloat, bool silent, ref float[] output)
            {
                int outFrames = (inRate == OutputSampleRate)
                    ? inFrames
                    : Math.Max(1, (int)Math.Round((double)inFrames * OutputSampleRate / inRate));
                int needed = outFrames * OutputChannels;
                if (output.Length < needed) output = new float[needed];

                if (silent)
                {
                    Array.Clear(output, 0, needed);
                    return needed;
                }

                // 먼저 입력을 스테레오 float 로 변환한 뒤 필요 시 선형 리샘플링한다.
                float[] stereo = (inRate == OutputSampleRate) ? output : new float[inFrames * 2];
                int byteLen = inFrames * blockAlign;
                byte[] raw = new byte[byteLen];
                Marshal.Copy(dataPtr, raw, 0, byteLen);

                int bytesPerSample = Math.Max(1, bitsPerSample / 8);
                for (int i = 0; i < inFrames; i++)
                {
                    int frameOff = i * blockAlign;
                    float left = 0f, right = 0f;
                    if (channels == 1)
                    {
                        float s = ReadSample(raw, frameOff, bitsPerSample, isFloat);
                        left = s; right = s;
                    }
                    else
                    {
                        left = ReadSample(raw, frameOff, bitsPerSample, isFloat);
                        right = ReadSample(raw, frameOff + bytesPerSample, bitsPerSample, isFloat);
                        // 다채널(5.1/7.1)인 경우 중앙/서라운드 채널을 약하게 섞어 소리가 빠지지 않게 한다.
                        if (channels >= 3 && frameOff + bytesPerSample * 2 + bytesPerSample <= raw.Length)
                        {
                            float center = ReadSample(raw, frameOff + bytesPerSample * 2, bitsPerSample, isFloat) * 0.5f;
                            left += center; right += center;
                        }
                    }
                    stereo[i * 2] = left;
                    stereo[i * 2 + 1] = right;
                }

                if (inRate == OutputSampleRate) return needed;

                double step = (double)(inFrames - 1) / Math.Max(1, outFrames - 1);
                for (int j = 0; j < outFrames; j++)
                {
                    double pos = j * step;
                    int idx = (int)pos;
                    if (idx >= inFrames - 1) idx = Math.Max(0, inFrames - 2);
                    float frac = (float)(pos - idx);
                    int i0 = idx * 2;
                    int i1 = Math.Min(inFrames - 1, idx + 1) * 2;
                    output[j * 2] = stereo[i0] + (stereo[i1] - stereo[i0]) * frac;
                    output[j * 2 + 1] = stereo[i0 + 1] + (stereo[i1 + 1] - stereo[i0 + 1]) * frac;
                }
                return needed;
            }

            private static float ReadSample(byte[] raw, int offset, int bits, bool isFloat)
            {
                if (offset < 0 || offset + (bits / 8) > raw.Length) return 0f;
                if (isFloat && bits == 32) return BitConverter.ToSingle(raw, offset);
                if (bits == 16) return BitConverter.ToInt16(raw, offset) / 32768f;
                if (bits == 24)
                {
                    int v = raw[offset] | (raw[offset + 1] << 8) | ((sbyte)raw[offset + 2] << 16);
                    return v / 8388608f;
                }
                if (bits == 32) return BitConverter.ToInt32(raw, offset) / 2147483648f;
                if (bits == 8) return (raw[offset] - 128) / 128f;
                return 0f;
            }
        }

        private readonly WasapiSource systemSource;
        private readonly WasapiSource micSource;
        private NamedPipeServerStream pipe;
        private Thread pumpThread;
        private volatile bool stop;

        internal string PipeName { get; private set; }
        internal string PipePath { get { return @"\\.\pipe\" + PipeName; } }
        internal bool HasAudio { get; private set; }
        internal string Note { get; private set; }

        internal static AudioCaptureMixer TryCreate(bool wantSystem, bool wantMic, out string note)
        {
            note = "";
            if (!wantSystem && !wantMic) return null;

            WasapiSource sys = null, mic = null;
            string sysErr = "", micErr = "";

            if (wantSystem)
            {
                sys = new WasapiSource(true);
                if (!sys.ProbeAndStart()) { sysErr = sys.Error; sys.Stop(); sys = null; }
            }
            if (wantMic)
            {
                mic = new WasapiSource(false);
                if (!mic.ProbeAndStart()) { micErr = mic.Error; mic.Stop(); mic = null; }
            }

            if (sys == null && mic == null)
            {
                if (sysErr.Length > 0 && micErr.Length > 0) note = "오디오 장치 없음 (영상만 녹화)";
                else note = (sysErr.Length > 0 ? sysErr : micErr) + " (영상만 녹화)";
                return null;
            }

            if (sys != null && mic != null) note = "시스템 소리 + 마이크";
            else if (sys != null) note = wantMic ? "시스템 소리 (마이크 없음)" : "시스템 소리";
            else note = wantSystem ? "마이크 (시스템 소리 없음)" : "마이크";

            return new AudioCaptureMixer(sys, mic, note);
        }

        private AudioCaptureMixer(WasapiSource sys, WasapiSource mic, string audioNote)
        {
            systemSource = sys;
            micSource = mic;
            Note = audioNote;
            HasAudio = true;
            PipeName = "WorkBridgeAudio_" + Guid.NewGuid().ToString("N");
            pipe = new NamedPipeServerStream(PipeName, PipeDirection.Out, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, ChunkFrames * OutputChannels * 2 * 8);

            pumpThread = new Thread(PumpLoop);
            pumpThread.IsBackground = true;
            pumpThread.Name = "WorkBridge.AudioPipe";
            pumpThread.Start();
        }

        private void PumpLoop()
        {
            try
            {
                IAsyncResult wait = pipe.BeginWaitForConnection(null, null);
                while (!stop && !wait.AsyncWaitHandle.WaitOne(100)) { }
                if (stop) return;
                pipe.EndWaitForConnection(wait);

                float[] mix = new float[ChunkFrames * OutputChannels];
                byte[] pcm = new byte[ChunkFrames * OutputChannels * 2];
                Stopwatch clock = Stopwatch.StartNew();
                long chunkIndex = 0;

                while (!stop && pipe.IsConnected)
                {
                    long dueMs = chunkIndex * ChunkMs;
                    long nowMs = clock.ElapsedMilliseconds;
                    if (dueMs > nowMs)
                    {
                        int sleep = (int)Math.Min(25, dueMs - nowMs);
                        if (sleep > 0) Thread.Sleep(sleep);
                        continue;
                    }
                    chunkIndex++;

                    Array.Clear(mix, 0, mix.Length);
                    if (systemSource != null) systemSource.MixInto(mix, mix.Length);
                    if (micSource != null) micSource.MixInto(mix, mix.Length);

                    for (int i = 0; i < mix.Length; i++)
                    {
                        float v = mix[i];
                        if (v > 1.0f) v = 1.0f;
                        else if (v < -1.0f) v = -1.0f;
                        short sample = (short)(v * 32767f);
                        pcm[i * 2] = (byte)(sample & 0xFF);
                        pcm[i * 2 + 1] = (byte)((sample >> 8) & 0xFF);
                    }

                    pipe.Write(pcm, 0, pcm.Length);
                    pipe.Flush();
                }
            }
            catch { }
        }

        public void Dispose()
        {
            stop = true;
            if (pipe != null) { try { pipe.Dispose(); } catch { } pipe = null; }
            if (pumpThread != null) { try { pumpThread.Join(1000); } catch { } pumpThread = null; }
            if (systemSource != null) systemSource.Stop();
            if (micSource != null) micSource.Stop();
        }
    }
}
