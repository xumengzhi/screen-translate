using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using ScreenTranslate.DialogueLab;
using ScreenTranslate.Prototype;

namespace ScreenTranslate.WindowLab;

// A reader exists only for one foreground visit. All state changes run on the UI dispatcher.
internal sealed class LiveReader(IWindowFocus desktop, WindowTarget target, Rectangle area, string title, bool allowSensitive,
    SubtitleSession history,
    Action<LiveReader, LiveReader.Update> report) : IDisposable
{
    internal enum Phase { Reading, Moving, Working, Display, Empty, Private, Unavailable, Error }
    internal record Update(Phase Phase, IReadOnlyList<ScreenText>? Lines = null, string[]? Output = null, LineStyle?[]? Styles = null);
    private readonly CancellationTokenSource lifetime = new();
    private readonly LocalTranslator model = new();
    private Page? current;
    private MotionReader? motion;

    private void StopMotion()
    {
        motion?.Dispose();
        motion = null;
        history.Pause();
    }
    private Task? translating;
    private bool disposed;
    internal WindowTarget Target => target;
    internal Rectangle Area => area;
    internal bool StillHere => !disposed && target.Current && desktop.Foreground == target.Handle && target.Title() == title
        && WindowCapture.ClientArea(target.Handle) == area;

    // Single glyphs and impossibly wide words are often edges of the scene
    // when the animation stops and full-page OCR resumes.
    internal static bool PlausiblePageLine(ScreenText line) =>
        line.Text.Length is >= 2 and <= 300 && line.Bounds.Width <= 1.6 * line.Bounds.Height * line.Text.Length;

    private sealed class Page(IReadOnlyList<ScreenText> lines, LineStyle?[] styles)
    {
        public readonly Dictionary<string, string?> Results = [];
        public readonly Queue<string> Needed = new(lines.Where(PlausiblePageLine)
            .Select(line => line.Text).Where(TextPolicy.CanTranslate).Distinct());
        public bool Dirty = true;

        public Update Render()
        {
            Dirty = false;
            var output = lines.Select(l => PlausiblePageLine(l) ? Results.GetValueOrDefault(l.Text) ?? l.Text : l.Text).ToArray();
            if (!output.SequenceEqual(lines.Select(l => l.Text)))
                return new Update(Phase.Display, lines, output, styles);
            return new Update(Needed.Count == 0 ? Phase.Empty : Phase.Working);
        }
    }

    internal async Task RunAsync()
    {
        var token = lifetime.Token;
        int misses = 0;
        long lastChange = -2000, priorChange = -2000, nextFingerprint = 0;
        bool grant = allowSensitive;
        byte[]? previous = null;
        try
        {
            while (StillHere)
            {
                if (translating?.IsFaulted == true) await translating;
                using var bitmap = await WindowCapture.ReadAsync(target.Handle, area, token);
                if (!StillHere) return;
                if (bitmap == null)
                {
                    current = null;
                    previous = null;
                    StopMotion();
                    lastChange = priorChange = -2000;
                    grant = false;
                    if (++misses >= 3)
                    {
                        report(this, new(Phase.Unavailable));
                        return;
                    }
                    report(this, new(Phase.Reading));
                    await Task.Delay(450, token);
                    continue;
                }
                misses = 0;
                // Active captions have their own stroke check on every frame. During
                // playback the full digest is needed only to detect a paused video.
                bool checkPage = motion == null || Environment.TickCount64 >= nextFingerprint;
                var digest = checkPage ? await Task.Run(() => Fingerprint(bitmap, token), token) : previous!;
                if (checkPage) nextFingerprint = Environment.TickCount64 + 340;
                if (!StillHere) return;
                bool changed = previous == null || !digest.AsSpan().SequenceEqual(previous);
                long now = Environment.TickCount64;
                // Slow typing has unchanged frames between letters. Count three
                // distinct changes in a short window, not three adjacent frames.
                bool moving = changed && now - priorChange <= 1150;
                if (changed)
                {
                    if (previous != null) grant = false;
                    previous = digest;
                    priorChange = lastChange;
                    lastChange = now;
                    current = null;
                    if (!grant && TextPolicy.SensitiveTitle(title))
                    {
                        report(this, new(Phase.Private));
                        return;
                    }
                }
                if (motion == null && moving)
                {
                    var visit = history.BeginPage(desktop.Foreground);
                    if (visit == null) return;
                    motion = new MotionReader(model, area, history, visit, token);
                }
                if (motion != null)
                {
                    // Visual novels often stop moving once a line has been typed.
                    // Keep that translation until the scene changes instead of
                    // replacing it with separate page translations of each row.
                    long idleMs = now - lastChange;
                    bool still = idleMs >= 1500;
                    if (!still || motion.KeepWhenStill(idleMs))
                    {
                        var result = motion.Step(bitmap, still);
                        if (result != null) report(this, result);
                        if (result?.Phase == Phase.Private || disposed) return;
                        await Task.Delay(still ? 210 : 100, token);
                        continue;
                    }
                    StopMotion();
                    report(this, new(Phase.Reading));
                }
                if (changed)
                {
                    report(this, new(Phase.Reading));
                    // After a scene change, sample across a slow keystroke before a
                    // full page OCR pass can block the next motion observation.
                    await Task.Delay(priorChange < 0 ? 160 : 330, token);
                    continue;
                }
                if (current == null)
                {
                    var lines = await Task.Run(async () =>
                    {
                        using var stream = new MemoryStream();
                        bitmap.Save(stream, ImageFormat.Png);
                        return await ScreenOcr.ReadImageAsync(stream, area, token);
                    }, token);
                    if (!StillHere) return;
                    if (!grant && TextPolicy.SensitivePage(lines.Select(l => l.Text)))
                    {
                        report(this, new(Phase.Private));
                        return;
                    }
                    current = new Page(lines, lines.Select(line => LinePalette.Sample(bitmap, area, line.Bounds)).ToArray());
                    // Re-check the actual frame before starting inference.
                    continue;
                }
                var page = current!;
                if (translating == null || translating.IsCompleted)
                {
                    if (translating != null) await translating;
                    translating = page.Needed.Count == 0 ? null : TranslatePageAsync(page, token);
                }
                if (page.Dirty) report(this, page.Render());
                await Task.Delay(translating is { IsCompleted: false } ? 240 : 460, token);
            }
        }
        catch (Exception) when (disposed || token.IsCancellationRequested) { }
        catch (Exception)
        {
            // Do not expose OCR text or native diagnostics in notifications.
            if (!disposed) report(this, new(Phase.Error));
        }
    }

    private async Task TranslatePageAsync(Page page, CancellationToken token)
    {
        while (current == page && StillHere && page.Needed.TryPeek(out string? source))
        {
            string output = await model.TranslateAsync(source, "", token);
            if (current != page || !StillHere) return;
            page.Needed.Dequeue();
            page.Results[source] = TextPolicy.Guard(source, output);
            page.Dirty = true; // Display only after the next successful pixel check.
        }
    }

    private static byte[] Fingerprint(Bitmap bitmap, CancellationToken token)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var row = new byte[bitmap.Width * 4];
        var data = bitmap.LockBits(new Rectangle(System.Drawing.Point.Empty, bitmap.Size),
            ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
        try
        {
            for (int y = 0; y < data.Height; y++)
            {
                token.ThrowIfCancellationRequested();
                Marshal.Copy(data.Scan0 + y * data.Stride, row, 0, row.Length);
                hash.AppendData(row);
            }
            return hash.GetHashAndReset();
        }
        finally
        {
            Array.Clear(row);
            bitmap.UnlockBits(data);
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        current = null;
        lifetime.Cancel();
        StopMotion();
        model.Dispose();
        lifetime.Dispose();
        if (translating != null)
            _ = translating.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
    }
}
