using System.Diagnostics;
using System.Text.Json;
namespace PersonalRecorder;
public sealed class Recorder
{
    readonly string ffmpeg = System.IO.Path.Combine(AppContext.BaseDirectory, "ffmpeg.exe");
    readonly List<AudioTrack> audio = [];
    readonly List<string> log = [];
    Process? video;
    Task? stdout, stderr;
    string work = "", destination = "";
    public Stopwatch Clock { get; } = new();
    public bool HasExited => video?.HasExited ?? false;
    public string RecoveryFolder => work;
    static Process NewProcess(string exe, IEnumerable<string> args)
    {
        var info = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        return new Process { StartInfo = info };
    }
    public async Task Start(RecordingPlan plan)
    {
        if (!File.Exists(ffmpeg)) throw new FileNotFoundException("Рядом с программой нет ffmpeg.exe. Распакуй весь архив.");
        Directory.CreateDirectory(plan.Folder);
        var probe = await Run(["-hide_banner", "-f", "lavfi", "-i", "color=size=128x128:rate=1", "-frames:v", "1", "-c:v", "h264_nvenc", "-f", "null", "-"]);
        if (probe.Code != 0) throw new InvalidOperationException("NVENC недоступен. Установи актуальный драйвер NVIDIA и перезапусти программу.\n" + probe.Error[^Math.Min(800, probe.Error.Length)..]);
        string name = $"Запись_{DateTime.Now:yyyy-MM-dd_HH-mm-ss}_{Guid.NewGuid().ToString("N")[..4]}";
        destination = System.IO.Path.Combine(plan.Folder, name + ".mp4");
        work = System.IO.Path.Combine(plan.Folder, name + "_session");
        Directory.CreateDirectory(work);
        try
        {
            // Open devices before starting video so unavailable microphone errors cannot lose a recording.
            if (plan.SystemAudio) audio.Add(new AudioTrack(true, System.IO.Path.Combine(work, "system.pcm"), Clock));
            if (plan.Microphone) audio.Add(new AudioTrack(false, System.IO.Path.Combine(work, "microphone.pcm"), Clock));
            var args = plan.VideoArguments(System.IO.Path.Combine(work, "video.mkv"));
            File.WriteAllText(System.IO.Path.Combine(work, "recording.json"), JsonSerializer.Serialize(new { plan, destination }, new JsonSerializerOptions { WriteIndented = true }));
            WriteRecovery();
            video = NewProcess(ffmpeg, args);
            var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            video.Start();
            stderr = Task.Run(async () => { while (await video.StandardError.ReadLineAsync() is { } line) { lock(log) { log.Add(line); if(log.Count > 400) log.RemoveAt(0); } } });
            stdout = Task.Run(async () => { while (await video.StandardOutput.ReadLineAsync() is { } line) if (line.StartsWith("frame=") && int.TryParse(line.AsSpan(6), out var frames) && frames > 0) ready.TrySetResult(); });
            var exit = video.WaitForExitAsync();
            if (await Task.WhenAny(ready.Task, exit, Task.Delay(15000)) != ready.Task)
                throw new InvalidOperationException("Не удалось начать захват экрана.\n" + GetLog());
            Clock.Restart();
            foreach (var track in audio) track.Start();
        }
        catch
        {
            if (video is { HasExited: false }) { video.Kill(true); await video.WaitForExitAsync(); }
            foreach (var track in audio) track.Dispose();
            audio.Clear();
            SaveLog();
            throw;
        }
    }
    string GetLog() { lock(log) return string.Join(Environment.NewLine, log.TakeLast(12)); }
    void SaveLog() { if (Directory.Exists(work)) File.WriteAllText(System.IO.Path.Combine(work, "ffmpeg.log"), GetLog()); }
    string[] MuxArguments(string output) => MediaCommands.Mux(System.IO.Path.Combine(work, "video.mkv"), audio.Select(t => new AudioInput(t.Path, t.RawFormat, t.Format.SampleRate, t.Format.Channels)).ToArray(), output);
    void WriteRecovery()
    {
        // Use ArgumentList via PowerShell, preserving non-ASCII paths and avoiding shell expansion.
        var args = MuxArguments(destination);
        string escaped = string.Join(",\n", args.Select(a => "'" + a.Replace("'", "''") + "'"));
        string exe = ffmpeg.Replace("'", "''");
        File.WriteAllText(System.IO.Path.Combine(work, "recover.ps1"), "$ErrorActionPreference = 'Stop'\n$ffmpegArgs = @(\n" + escaped + "\n)\n& '" + exe + "' @ffmpegArgs\nif ($LASTEXITCODE -ne 0) { throw 'FFmpeg failed' }\n", new System.Text.UTF8Encoding(true));
    }
    public async Task<string> Stop()
    {
        double duration = Clock.Elapsed.TotalSeconds;
        Clock.Stop();
        Exception? error = null;
        try
        {
            // Stop all devices even when one fails; video is always closed below.
            foreach(var track in audio) { try { await track.Stop(duration); } catch(Exception e) { error ??= e; } }
            if (video is { HasExited: false })
            {
                await video.StandardInput.WriteLineAsync("q");
                try { await video.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(20)); }
                catch(TimeoutException) { video.Kill(true); await video.WaitForExitAsync(); error ??= new IOException("Захват завис. Исходники оставлены для восстановления."); }
            }
            if(stdout != null) await stdout;
            if(stderr != null) await stderr;
            SaveLog();
            if(video?.ExitCode != 0) error ??= new IOException("FFmpeg остановился с ошибкой. " + GetLog());
            if(error != null) throw error;
            foreach(var track in audio) track.Dispose();
            var pending = System.IO.Path.Combine(work, "final.mp4");
            var result = await Run(MuxArguments(pending));
            if(result.Code != 0) throw new IOException("Не удалось собрать MP4. " + result.Error[^Math.Min(1200,result.Error.Length)..]);
            File.Move(pending, destination);
            Directory.Delete(work, true);
            return destination;
        }
        finally { foreach(var track in audio) track.Dispose(); video?.Dispose(); video = null; }
    }
    async Task<(int Code, string Error)> Run(IEnumerable<string> args)
    {
        using var p = NewProcess(ffmpeg, args);
        p.Start();
        var err = p.StandardError.ReadToEndAsync();
        var output = p.StandardOutput.ReadToEndAsync();
        await p.WaitForExitAsync();
        await output;
        return (p.ExitCode, await err);
    }
}
