using System.Diagnostics;
using System.Text.Json;
using PersonalRecorder;
static async Task<string> Run(string exe, IEnumerable<string> args)
{
    var info = new ProcessStartInfo(exe) { RedirectStandardOutput=true, RedirectStandardError=true, UseShellExecute=false };
    foreach(var a in args) info.ArgumentList.Add(a);
    using var p=Process.Start(info)!;
    var output=p.StandardOutput.ReadToEndAsync(); var error=p.StandardError.ReadToEndAsync();
    await p.WaitForExitAsync();
    if(p.ExitCode!=0) throw new Exception(await error);
    return await output;
}
string dir=Path.Combine(Directory.GetCurrentDirectory(),"fixtures");Directory.CreateDirectory(dir);
string video=Path.Combine(dir,"экран с пробелами.mkv");
await Run("ffmpeg", ["-y","-f","lavfi","-i","color=c=blue:s=160x90:r=30:d=2","-c:v","libx264",video]);
// Two different formats and lengths exercise resampling, mono/stereo mixing and final silence padding.
string one=Path.Combine(dir,"system.pcm"),two=Path.Combine(dir,"microphone.pcm");
File.WriteAllBytes(one,new byte[48000*2*4]); File.WriteAllBytes(two,new byte[44100*2*3]);
AudioInput[] tracks=[new(one,"f32le",48000,2),new(two,"s16le",44100,1)];
for(int count=0;count<=2;count++)
{
    string output=Path.Combine(dir,$"результат {count}.mp4");
    await Run("ffmpeg",MediaCommands.Mux(video,tracks.Take(count).ToArray(),output));
    using var doc=JsonDocument.Parse(await Run("ffprobe",["-v","error","-show_streams","-show_format","-of","json",output]));
    var streams=doc.RootElement.GetProperty("streams").EnumerateArray().ToArray();
    if(streams.Count(s=>s.GetProperty("codec_type").GetString()=="video")!=1 || streams.Length!=(count==0?1:2)) throw new Exception("Wrong stream count");
    if(streams[0].GetProperty("codec_name").GetString()!="h264") throw new Exception("Video codec changed");
    double duration=double.Parse(doc.RootElement.GetProperty("format").GetProperty("duration").GetString()!,System.Globalization.CultureInfo.InvariantCulture);
    if(duration<1.99 || duration>2.25) throw new Exception("Incorrect duration: "+duration);
    Console.WriteLine($"PASS: {count} audio sources, H.264 retained, {duration:F3}s, Unicode paths");
}
