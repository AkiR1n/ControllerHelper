using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace ControllerHelper;

internal sealed record AudioHealth(
    bool Found,
    bool HasRender,
    bool HasCapture,
    int Channels,
    uint ChannelMask,
    bool Quadraphonic,
    int VolumePercent,
    bool RenderMuted,
    bool MicMuted,
    bool DefaultRenderHijacked,
    bool DefaultCaptureHijacked,
    string DeviceName);

internal sealed class AudioGuard : IDisposable
{
    static readonly AudioHealth Empty = new(false, false, false, 0, 0u, false, 0, false, false, false, false, "");

    readonly List<Action> restore = new();
    readonly List<MMDevice> devices = new();

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi, Pack = 2)]
    internal sealed class QuadPcmWaveFormat : WaveFormat
    {
        static readonly Guid PcmSubFormat = new("00000001-0000-0010-8000-00aa00389b71");
        readonly short wValidBitsPerSample;
        readonly int dwChannelMask;
        readonly Guid subFormat;

        public QuadPcmWaveFormat(int sampleRate, int bits = 16, int channels = 4, uint channelMask = 0x33u)
            : base(sampleRate, bits, channels)
        {
            waveFormatTag = WaveFormatEncoding.Extensible;
            extraSize = 22;
            wValidBitsPerSample = (short)bits;
            dwChannelMask = unchecked((int)channelMask);
            subFormat = PcmSubFormat;
        }

        public override void Serialize(BinaryWriter writer)
        {
            base.Serialize(writer);
            writer.Write(wValidBitsPerSample);
            writer.Write(dwChannelMask);
            byte[] guid = subFormat.ToByteArray();
            writer.Write(guid, 0, guid.Length);
        }
    }

    public static bool IsQuadraphonic(int channels, uint channelMask) =>
        channels >= 4 && (channelMask == 0u || (channelMask & 0x33u) == 0x33u || (channelMask & 0x603u) == 0x603u);

    internal static uint ReadChannelMask(WaveFormat fmt)
    {
        if (fmt.Encoding != WaveFormatEncoding.Extensible || fmt.ExtraSize < 22) return 0u;
        using var ms = new MemoryStream(48);
        using (var bw = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true))
            fmt.Serialize(bw);
        return ms.Length >= 28 ? BinaryPrimitives.ReadUInt32LittleEndian(ms.GetBuffer().AsSpan(24, 4)) : 0u;
    }

    static bool IsDualSense(MMDevice d)
    {
        try { return d.FriendlyName.Contains("DualSense", StringComparison.OrdinalIgnoreCase); }
        catch { return false; }
    }

    public static AudioHealth Inspect()
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            bool hasRender = false, hasCapture = false;
            int channels = 0, volumePercent = 0;
            uint channelMask = 0u;
            bool renderMuted = false, micMuted = false;
            string deviceName = "";

            foreach (var d in enumerator.EnumerateAudioEndPoints(DataFlow.All, DeviceState.Active))
            {
                using (d)
                {
                    if (!IsDualSense(d)) continue;
                    if (d.DataFlow == DataFlow.Render && !hasRender)
                    {
                        hasRender = true;
                        deviceName = d.FriendlyName;
                        try
                        {
                            using var client = d.AudioClient;
                            var mix = client.MixFormat;
                            channels = mix.Channels;
                            channelMask = ReadChannelMask(mix);
                        }
                        catch { }
                        try
                        {
                            var vol = d.AudioEndpointVolume;
                            volumePercent = Math.Clamp((int)Math.Round(vol.MasterVolumeLevelScalar * 100f), 0, 100);
                            renderMuted = vol.Mute;
                        }
                        catch { }
                    }
                    else if (d.DataFlow == DataFlow.Capture && !hasCapture)
                    {
                        hasCapture = true;
                        if (string.IsNullOrEmpty(deviceName)) deviceName = d.FriendlyName;
                        try { micMuted = d.AudioEndpointVolume.Mute; }
                        catch { }
                    }
                }
            }

            bool defaultRenderHijacked = false;
            try
            {
                if (enumerator.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia))
                {
                    using var defRender = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                    defaultRenderHijacked = IsDualSense(defRender);
                }
            }
            catch { }

            bool defaultCaptureHijacked = false;
            try
            {
                if (enumerator.HasDefaultAudioEndpoint(DataFlow.Capture, Role.Multimedia))
                {
                    using var defCapture = enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Multimedia);
                    defaultCaptureHijacked = IsDualSense(defCapture);
                }
            }
            catch { }

            bool found = hasRender || hasCapture;
            bool quad = hasRender && IsQuadraphonic(channels, channelMask);
            return new AudioHealth(
                found, hasRender, hasCapture,
                channels, channelMask, quad,
                volumePercent, renderMuted, micMuted,
                defaultRenderHijacked, defaultCaptureHijacked,
                deviceName);
        }
        catch
        {
            return Empty;
        }
    }

    public static byte[] BuildQuadHapticPcm(int sampleRate = 48000)
    {
        if (sampleRate <= 0) throw new ArgumentOutOfRangeException(nameof(sampleRate));
        int frames = (int)Math.Round(sampleRate * 0.42);
        var pcm = new byte[frames * 8];
        const double freq = 120.0;
        const double amp = 18000.0;
        const double pulseLen = 0.18;
        const double rightStart = 0.22;
        const double rightEnd = rightStart + pulseLen;

        for (int i = 0; i < frames; i++)
        {
            double t = i / (double)sampleRate;
            short left = 0, right = 0;
            if (t <= pulseLen)
            {
                double u = t / pulseLen;
                double w = 0.5 * (1.0 - Math.Cos(2.0 * Math.PI * u));
                left = (short)Math.Round(amp * w * Math.Sin(2.0 * Math.PI * freq * t));
            }
            else if (t >= rightStart && t <= rightEnd)
            {
                double tr = t - rightStart;
                double u = tr / pulseLen;
                double w = 0.5 * (1.0 - Math.Cos(2.0 * Math.PI * u));
                right = (short)Math.Round(amp * w * Math.Sin(2.0 * Math.PI * freq * tr));
            }
            int offset = i * 8;
            BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(offset + 4, 2), left);
            BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(offset + 6, 2), right);
        }
        return pcm;
    }

    public static byte[] BuildSpeakerChimePcm(int sampleRate = 48000)
    {
        if (sampleRate <= 0) throw new ArgumentOutOfRangeException(nameof(sampleRate));
        int frames = (int)Math.Round(sampleRate * 0.45);
        int half = frames / 2;
        double halfDur = half / (double)sampleRate;
        var pcm = new byte[frames * 4];
        for (int i = 0; i < frames; i++)
        {
            bool second = i >= half;
            double t = (second ? i - half : i) / (double)sampleRate;
            double envelope = Math.Min(1.0, t * 80.0) * Math.Min(1.0, Math.Max(0.0, (halfDur - t) * 10.0));
            short sample = (short)Math.Round(3000.0 * envelope * Math.Sin(2.0 * Math.PI * (second ? 659.0 : 523.0) * t));
            int offset = i * 4;
            BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(offset, 2), sample);
            BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(offset + 2, 2), sample);
        }
        return pcm;
    }

    static (MMDevice? Device, string? Error) FindUniqueRenderEndpoint()
    {
        using var enumerator = new MMDeviceEnumerator();
        MMDevice? speaker = null;
        try
        {
            foreach (var d in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            {
                if (!IsDualSense(d)) { d.Dispose(); continue; }
                if (speaker != null)
                {
                    d.Dispose();
                    speaker.Dispose();
                    return (null, "发现多个 DualSense 播放设备，请只连接一只手柄。");
                }
                speaker = d;
            }
            if (speaker == null)
                return (null, "未找到 DualSense 播放设备，请用 USB 连接并检查 Windows 音频设置。");
            return (speaker, null);
        }
        catch
        {
            speaker?.Dispose();
            throw;
        }
    }

    public static string PlayQuadHapticsTest()
    {
        MMDevice? speaker = null;
        try
        {
            string? findError;
            (speaker, findError) = FindUniqueRenderEndpoint();
            if (speaker == null) return findError!;

            int channels;
            uint mask;
            using (var client = speaker.AudioClient)
            {
                var fmt = client.MixFormat;
                channels = fmt.Channels;
                mask = ReadChannelMask(fmt);
            }
            if (!IsQuadraphonic(channels, mask))
                return "当前为 " + channels + " 声道，无法驱动 3/4 声道原生触觉，请先配置为四声道。";

            var vol = speaker.AudioEndpointVolume;
            if (vol.Mute || vol.MasterVolumeLevelScalar <= 0f)
                return "手柄音频已静音或音量为零，请调高触觉音量。";

            uint playMask = (mask == 0u || (mask & 0x33u) == 0x33u) ? 0x33u : 0x603u;
            var waveFormat = new QuadPcmWaveFormat(48000, 16, 4, playMask);
            using var memory = new MemoryStream(BuildQuadHapticPcm(48000));
            using var stream = new RawSourceWaveStream(memory, waveFormat);
            using var output = new WasapiOut(speaker, AudioClientShareMode.Shared, false, 60);
            var done = new TaskCompletionSource<Exception?>(TaskCreationOptions.RunContinuationsAsynchronously);
            output.PlaybackStopped += (_, e) => done.TrySetResult(e.Exception);
            output.Init(stream);
            output.Play();
            if (!done.Task.Wait(2500))
            {
                output.Stop();
                return "触觉播放超时，请检查手柄音频设备。";
            }
            var error = done.Task.Result;
            return error == null ? "4 声道左右触觉脉冲已发送。" : "触觉播放出错 · " + error.Message;
        }
        finally
        {
            speaker?.Dispose();
        }
    }

    public static string PlaySpeakerChime()
    {
        MMDevice? speaker = null;
        try
        {
            string? findError;
            (speaker, findError) = FindUniqueRenderEndpoint();
            if (speaker == null) return findError!;

            var vol = speaker.AudioEndpointVolume;
            if (vol.Mute || vol.MasterVolumeLevelScalar <= 0f)
                return "手柄音频已静音或音量为零。";

            using var memory = new MemoryStream(BuildSpeakerChimePcm(48000));
            using var stream = new RawSourceWaveStream(memory, new WaveFormat(48000, 16, 2));
            using var output = new WasapiOut(speaker, AudioClientShareMode.Shared, false, 60);
            var done = new TaskCompletionSource<Exception?>(TaskCreationOptions.RunContinuationsAsynchronously);
            output.PlaybackStopped += (_, e) => done.TrySetResult(e.Exception);
            output.Init(stream);
            output.Play();
            if (!done.Task.Wait(3000))
            {
                output.Stop();
                return "播放超时，请检查手柄音频设备。";
            }
            var error = done.Task.Result;
            return error == null ? "测试音已播放。" : "播放出错 · " + error.Message;
        }
        finally
        {
            speaker?.Dispose();
        }
    }

    public static void OpenSoundControlPanel()
    {
        using var proc = Process.Start(new ProcessStartInfo("rundll32.exe", "shell32.dll,Control_RunDLL mmsys.cpl,,0")
        {
            UseShellExecute = true
        });
    }

    public static string Describe()
    {
        using var enumerator = new MMDeviceEnumerator();
        var labels = new List<string>();
        foreach (var d in enumerator.EnumerateAudioEndPoints(DataFlow.All, DeviceState.Active))
        {
            using (d)
            {
                if (!IsDualSense(d)) continue;
                if (d.DataFlow == DataFlow.Render)
                {
                    string suffix = "";
                    try
                    {
                        using var client = d.AudioClient;
                        int ch = client.MixFormat.Channels;
                        if (ch > 0) suffix = $" ({ch}ch)";
                    }
                    catch { }
                    labels.Add("扬声器" + suffix);
                }
                else
                {
                    labels.Add("麦克风");
                }
            }
        }
        return string.Join(" · ", labels);
    }

    public void Apply(Profile p) => Apply(p.Speaker, p.MuteMic);

    public void Apply(int speaker, bool muteMic)
    {
        Dispose();
        if (speaker < 0 && !muteMic) return;
        using var enumerator = new MMDeviceEnumerator();
        try
        {
            foreach (var d in enumerator.EnumerateAudioEndPoints(DataFlow.All, DeviceState.Active))
            {
                bool keep;
                try { keep = IsDualSense(d); }
                catch { d.Dispose(); throw; }
                if (keep) devices.Add(d);
                else d.Dispose();
            }
            if (devices.Count == 0 || devices.GroupBy(d => d.DataFlow).Any(g => g.Count() > 1))
                throw new IOException("未找到唯一的 DualSense 音频端点");
            if (speaker < 0 && muteMic && !devices.Any(d => d.DataFlow == DataFlow.Capture))
                throw new IOException("未找到 DualSense USB 麦克风设备");

            foreach (var d in devices)
            {
                var volume = d.AudioEndpointVolume;
                if (d.DataFlow == DataFlow.Render && speaker >= 0)
                {
                    float old = volume.MasterVolumeLevelScalar;
                    volume.MasterVolumeLevelScalar = Math.Clamp(speaker, 0, 100) / 100f;
                    float set = volume.MasterVolumeLevelScalar;
                    restore.Add(() => { if (Math.Abs(volume.MasterVolumeLevelScalar - set) < .001f) volume.MasterVolumeLevelScalar = old; });
                }
                if (d.DataFlow == DataFlow.Capture && muteMic && !volume.Mute)
                {
                    volume.Mute = true;
                    restore.Add(() => { if (volume.Mute) volume.Mute = false; });
                }
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        foreach (var action in restore)
            try { action(); } catch (Exception e) { Log.Write(e.Message); }
        restore.Clear();
        foreach (var d in devices)
            try { d.Dispose(); } catch (Exception e) { Log.Write(e.Message); }
        devices.Clear();
    }
}
