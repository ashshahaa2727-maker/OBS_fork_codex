namespace PersonalRecorder;
public record AudioInput(string Path, string Format, int SampleRate, int Channels);
public static class MediaCommands
{
    public static string[] Mux(string video, IReadOnlyList<AudioInput> audio, string output)
    {
        var args = new List<string> { "-hide_banner", "-y", "-i", video };
        foreach(var track in audio) args.AddRange(["-f", track.Format, "-ar", track.SampleRate.ToString(), "-ac", track.Channels.ToString(), "-i", track.Path]);
        args.AddRange(["-map", "0:v:0", "-c:v", "copy"]);
        if(audio.Count > 0)
        {
            string filter = audio.Count == 2 ? "[1:a][2:a]amix=inputs=2:normalize=0,alimiter=limit=0.95,apad[a]" : "[1:a]apad[a]";
            args.AddRange(["-filter_complex", filter, "-map", "[a]", "-c:a", "aac", "-b:a", "192k", "-shortest"]);
        }
        args.AddRange(["-movflags", "+faststart", output]);
        return args.ToArray();
    }
}
