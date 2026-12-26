using System.Globalization;
namespace PersonalRecorder;
public record RecordingPlan(int X, int Y, int Width, int Height, int Fps, int TargetHeight, int Quality, bool SystemAudio, bool Microphone, string Folder)
{
    public string[] VideoArguments(string path) => ["-hide_banner", "-y", "-thread_queue_size", "32", "-f", "gdigrab", "-framerate", Fps.ToString(), "-draw_mouse", "1", "-offset_x", X.ToString(), "-offset_y", Y.ToString(), "-video_size", $"{Width}x{Height}", "-i", "desktop", "-vf", $"scale=-2:{Math.Min(Height, TargetHeight) / 2 * 2}", "-c:v", "h264_nvenc", "-preset", "p4", "-tune", "hq", "-rc", "vbr", "-cq", Quality.ToString(), "-b:v", "0", "-pix_fmt", "yuv420p", "-progress", "pipe:1", "-stats_period", "0.25", path];
    public static string Seconds(double seconds) => seconds.ToString("0.000", CultureInfo.InvariantCulture);
}
