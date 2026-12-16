using System.IO;
using RadialShortcut.Core;

namespace RadialShortcut.App.Tools;

/// <summary>
/// A file played backwards, small, for the Edit video preview: MediaElement only plays forwards,
/// and stepping it back frame by frame stutters. As when saving (see <see cref="Backwards"/>), the
/// file is made in stretches of a couple of seconds that are each turned around, sound too, and
/// joined last first, so a long recording doesn't fill the memory.
/// </summary>
internal static class ReversedPreview
{
    /// <summary>Pictures are made at most this tall: enough for the preview, quick to make.</summary>
    public const int Height = 360;

    private static readonly SemaphoreSlim Gate = new(1, 1); // one file at a time

    /// <summary>Makes the backwards copy of <paramref name="file"/> in <paramref name="folder"/> and returns its path.</summary>
    public static async Task<string> MakeAsync(string file, string folder, CancellationToken cancel)
    {
        await Gate.WaitAsync(cancel);
        var work = Path.Combine(folder, Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(work);
            var info = await Ffmpeg.ProbeAsync(file, cancel);
            var ext = info.Video ? "mp4" : "m4a";
            string[] picture = info.Video ? ["-c:v", "libx264", "-preset", "ultrafast", "-crf", "23", "-pix_fmt", "yuv420p", "-g", "15"] : ["-vn"];
            string[] sound = info.Audio ? ["-c:a", "aac", "-b:a", "128k"] : ["-an"];

            // Quoted, or the comma in min() would end the filter.
            string[] small = info.Video ? ["-vf", $"scale=-2:'min({Height},ih)'", "-force_key_frames", "expr:gte(t,n_forced*2)"] : [];
            await Ffmpeg.RunAsync(file, [.. small, .. picture, .. sound, "-f", "segment", "-segment_time", "2", "-reset_timestamps", "1"],
                Path.Combine(work, $"f%05d.{ext}"), null, cancel);

            var stretches = Directory.GetFiles(work, $"f*.{ext}").Order(StringComparer.Ordinal).Reverse().ToList();
            var parts = new List<string>();
            foreach (var stretch in stretches)
            {
                var part = Path.Combine(work, $"r{parts.Count:D5}.{ext}");
                string[] turn = [.. info.Video ? ["-vf", "reverse"] : (string[])[], .. info.Audio ? ["-af", "areverse"] : (string[])[]];
                await Ffmpeg.RunAsync(stretch, [.. turn, .. picture, .. sound], part, null, cancel);
                ToolRunner.TryDelete(stretch);
                parts.Add(part);
            }

            var list = Path.Combine(work, "parts.ffconcat");
            await File.WriteAllTextAsync(list, Backwards.PartList(parts), new System.Text.UTF8Encoding(false), cancel);
            var output = Path.Combine(folder, $"back-{Guid.NewGuid():N}.{ext}");
            await Ffmpeg.RunAsync(list, ["-c", "copy", "-movflags", "+faststart"], output, null, cancel, before: ["-f", "concat", "-safe", "0"]);
            return output;
        }
        finally
        {
            Gate.Release();
            try
            {
                Directory.Delete(work, recursive: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
    }
}
