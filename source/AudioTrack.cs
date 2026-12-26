using NAudio.Wave;
using NAudio.CoreAudioApi;
using System.Diagnostics;
namespace PersonalRecorder;
// PCM is stored separately until finalization, so long recordings do not hit WAV's 4 GB limit.
public sealed class AudioTrack : IDisposable
{
    readonly WasapiCapture capture;
    readonly FileStream stream;
    readonly Stopwatch clock;
    readonly object gate = new();
    readonly TaskCompletionSource stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
    Exception? failure;
    bool disposed;
    public string Path { get; }
    public WaveFormat Format { get; }
    public string RawFormat { get; }
    public AudioTrack(bool loopback, string path, Stopwatch clock)
    {
        this.clock = clock;
        capture = loopback ? new WasapiLoopbackCapture() : new WasapiCapture();
        Format = capture.WaveFormat;
        var standard = Format is WaveFormatExtensible ext ? ext.ToStandardWaveFormat() : Format;
        RawFormat = standard.Encoding == WaveFormatEncoding.IeeeFloat ? "f32le" : Format.BitsPerSample switch
        { 8 => "u8", 16 => "s16le", 24 => "s24le", 32 => "s32le", _ => throw new NotSupportedException("Не поддерживается формат аудиоустройства.") };
        Path = path;
        stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
        capture.DataAvailable += (_, e) =>
        {
            lock (gate)
            {
                if (failure != null) return;
                try
                {
                    // WASAPI loopback sends no packets during silence. Restore those gaps against the video clock.
                    var expected = (long)(clock.Elapsed.TotalSeconds * Format.AverageBytesPerSecond) - e.BytesRecorded;
                    if (expected - stream.Length > Format.AverageBytesPerSecond / 10) PadTo(expected);
                    stream.Write(e.Buffer, 0, e.BytesRecorded);
                }
                catch (Exception ex) { failure = ex; }
            }
        };
        capture.RecordingStopped += (_, e) => { failure ??= e.Exception; stopped.TrySetResult(); };
    }
    void PadTo(long bytes)
    {
        bytes -= bytes % Format.BlockAlign;
        var silence = new byte[65536 / Format.BlockAlign * Format.BlockAlign];
        if (RawFormat == "u8") Array.Fill(silence, (byte)128);
        while (stream.Length < bytes) stream.Write(silence, 0, (int)Math.Min(silence.Length, bytes - stream.Length));
    }
    public void Start() => capture.StartRecording();
    public async Task Stop(double duration)
    {
        capture.StopRecording();
        await stopped.Task.WaitAsync(TimeSpan.FromSeconds(10));
        lock (gate) { PadTo((long)(duration * Format.AverageBytesPerSecond)); stream.Flush(); }
        if (failure != null) throw new IOException("Ошибка записи звука", failure);
    }
    public string[] InputArguments() => ["-f", RawFormat, "-ar", Format.SampleRate.ToString(), "-ac", Format.Channels.ToString(), "-i", Path];
    public void Dispose() { if (disposed) return; disposed = true; capture.Dispose(); stream.Dispose(); }
}
