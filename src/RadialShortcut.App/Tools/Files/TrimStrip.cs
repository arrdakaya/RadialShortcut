using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using RadialShortcut.Core;

namespace RadialShortcut.App.Tools;

/// <summary>
/// A file's frames and its sound's loudness for the trim timeline, made by ffmpeg in the background.
/// Frames and Peaks are only touched on the UI thread; <see cref="Changed"/> is raised there too.
/// </summary>
internal sealed class TrimStrip
{
    public readonly List<TimeSpan> Times = []; // ascending
    public readonly List<ImageSource> Frames = [];
    public float[]? Peaks;
    public float Loudest = 1;
    public int FrameWidth, FrameHeight; // in pixels, once the first frame is in

    public event Action? Changed;

    private static readonly SemaphoreSlim Gate = new(1, 1); // one file at a time, so a batch of files doesn't start a crowd of ffmpegs

    /// <summary>
    /// Fills the strip: a frame every <see cref="FilmStrip.Step"/>, then the sound's peaks, each in an
    /// ffmpeg pass that pipes raw data back. Both run below normal priority so playback keeps the
    /// processor. Without ffmpeg there is no strip.
    /// </summary>
    public async Task FillAsync(string file, TimeSpan length, int height, Dispatcher ui, CancellationToken cancel)
    {
        if (length <= TimeSpan.Zero || !File.Exists(ToolDeps.PathOf(ToolDeps.Ffmpeg)))
            return;
        try
        {
            await Gate.WaitAsync(cancel);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        try
        {
            var info = await Ffmpeg.ProbeAsync(file, cancel);
            // The frames first, as they are what shows; each pass on its own, so one that fails
            // doesn't take the other with it.
            if (info.Video)
                await FramesAsync(file, length, height, info, ui, cancel);
            if (info.Audio)
                await PeaksAsync(file, ui, cancel);
        }
        catch (Exception)
        {
            // The strip is a help, not the job: whatever goes wrong (ffmpeg, a closed window), what
            // was made stays and the rest is left out.
        }
        finally
        {
            Gate.Release();
        }
    }

    private async Task PeaksAsync(string file, Dispatcher ui, CancellationToken cancel)
    {
        try
        {
            var raw = new MemoryStream();
            await RunAsync(file, [], ["-map", "0:a:0", "-vn", "-ac", "1", "-ar", Waveform.SampleRate.ToString(CultureInfo.InvariantCulture), "-f", "s16le", "-c:a", "pcm_s16le", "pipe:1"],
                async output => await output.CopyToAsync(raw, cancel), cancel);
            var peaks = Waveform.Peaks(raw.GetBuffer().AsSpan(0, (int)(raw.Length - raw.Length % 2)));
            await ui.InvokeAsync(() =>
            {
                Loudest = peaks.Length > 0 ? Math.Max(0.01f, peaks.Max()) : 1;
                Peaks = peaks;
                Changed?.Invoke();
            });
        }
        catch (Exception) when (!cancel.IsCancellationRequested)
        {
            // No sound line for this file; its frames still show.
        }
    }

    /// <summary>
    /// A frame every <see cref="FilmStrip.Step"/>, from keyframes only as that is quick. A file with
    /// few keyframes (a screen or phone recording can have one in the whole file) or one whose
    /// keyframes ffmpeg can't pick out gives too few that way, and is then decoded in full.
    /// </summary>
    private async Task FramesAsync(string file, TimeSpan length, int height, MediaInfo info, Dispatcher ui, CancellationToken cancel)
    {
        var aspect = info.Width > 0 && info.Height > 0 ? (double)info.Width / info.Height : 16 / 9.0;
        var h = height - height % 2;
        var w = Math.Clamp((int)Math.Round(h * aspect / 2) * 2, 2, h * 4);
        var step = FilmStrip.Step(length);
        var expected = (int)(length.TotalSeconds / step.TotalSeconds);

        var keyframes = await PassAsync(file, ["-skip_frame", "nokey"], step, w, h, cancel);
        if (keyframes.Distinct > 0 && keyframes.Distinct * 4 >= Math.Min(expected, 16)) // a keyframe every few frames' worth is enough
        {
            await ShowAsync(keyframes.Frames, w, h, step, ui);
            return;
        }
        var all = await PassAsync(file, [], step, w, h, cancel);
        await ShowAsync(all.Frames.Count >= keyframes.Frames.Count ? all.Frames : keyframes.Frames, w, h, step, ui);
    }

    private Task ShowAsync(List<ImageSource> frames, int w, int h, TimeSpan step, Dispatcher ui) =>
        ui.InvokeAsync(() =>
        {
            if (frames.Count == 0)
                return;
            FrameWidth = w;
            FrameHeight = h;
            Times.Clear();
            Frames.Clear();
            for (var k = 0; k < frames.Count; k++)
            {
                Times.Add(step * k);
                Frames.Add(frames[k]);
            }
            Changed?.Invoke();
        }).Task;

    /// <summary>One ffmpeg pass piping raw pixels back: the frames, and how many of them differ from the one before.</summary>
    private static async Task<(List<ImageSource> Frames, int Distinct)> PassAsync(string file, string[] before, TimeSpan step, int w, int h, CancellationToken cancel)
    {
        var frames = new List<ImageSource>();
        var distinct = 0;
        var rate = (1 / step.TotalSeconds).ToString("0.######", CultureInfo.InvariantCulture);
        var size = w * h * 4;
        try
        {
            await RunAsync(file, before,
                ["-map", "0:v:0", "-an", "-sn", "-vf", $"setpts=PTS-STARTPTS,fps={rate},scale={w}:{h},format=bgra", "-f", "rawvideo", "-pix_fmt", "bgra", "pipe:1"],
                async output =>
                {
                    var buffer = new byte[size];
                    var last = new byte[size];
                    while (true)
                    {
                        try
                        {
                            await output.ReadExactlyAsync(buffer, cancel);
                        }
                        catch (EndOfStreamException)
                        {
                            return;
                        }
                        if (frames.Count == 0 || !buffer.AsSpan().SequenceEqual(last))
                            distinct++;
                        Buffer.BlockCopy(buffer, 0, last, 0, size);
                        var image = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, buffer, w * 4);
                        image.Freeze();
                        frames.Add(image);
                    }
                }, cancel);
        }
        catch (Exception) when (!cancel.IsCancellationRequested)
        {
            // A frame that won't decode: what came before it stays.
        }
        return (frames, distinct);
    }

    /// <summary>Runs ffmpeg below normal priority, handing its output to <paramref name="read"/>.</summary>
    private static async Task RunAsync(string input, string[] before, string[] args, Func<Stream, Task> read, CancellationToken cancel)
    {
        var start = new ProcessStartInfo(ToolDeps.PathOf(ToolDeps.Ffmpeg))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var a in (string[])["-hide_banner", "-nostdin", "-loglevel", "error", .. before, "-i", input, .. args])
            start.ArgumentList.Add(a);
        using var process = Process.Start(start)!;
        try
        {
            process.PriorityClass = ProcessPriorityClass.BelowNormal;
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // Already gone, or not ours to change: it runs at normal priority.
        }
        using var kill = cancel.Register(() =>
        {
            try
            {
                process.Kill();
            }
            catch (InvalidOperationException)
            {
            }
        });
        var drain = process.StandardError.ReadToEndAsync(CancellationToken.None); // or a chatty file would fill the pipe and stall it
        await Task.Run(() => read(process.StandardOutput.BaseStream), CancellationToken.None);
        await process.WaitForExitAsync(CancellationToken.None);
        await drain;
        cancel.ThrowIfCancellationRequested();
    }
}
