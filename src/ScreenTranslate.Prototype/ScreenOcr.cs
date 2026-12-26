using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;

namespace ScreenTranslate.Prototype;

internal sealed record ScreenText(string Text, Int32Rect Bounds);

internal static partial class ScreenOcr
{
    private const string TesseractOverride = "SCREEN_TRANSLATE_TESSERACT";
    internal static async Task<IReadOnlyList<ScreenText>> ReadImageAsync(
        MemoryStream image, Rectangle bounds, CancellationToken token, bool japanese = true,
        bool separateBlocks = false)
    {
        token.ThrowIfCancellationRequested();
        var executable = FindTesseract();
        string output = await RecognizeImageAsync(executable, image, japanese, token, separateBlocks).ConfigureAwait(false);
        var lines = ReadTextLines(output, bounds);
        // A second full-resolution pass costs memory. Restrict it to empty, small frames.
        if (lines.Count != 0 || !japanese || (long)bounds.Width * bounds.Height > 1920 * 1200)
            return lines;

        token.ThrowIfCancellationRequested();
        using var retry = EnlargeLightText(image);
        output = await RecognizeImageAsync(executable, retry, japanese, token).ConfigureAwait(false);
        var enlarged = new Rectangle(0, 0, bounds.Width * 2, bounds.Height * 2);
        return ReadTextLines(output, enlarged)
            .Where(line => line.Text.Any(IsCjk))
            .Select(line => new ScreenText(line.Text, RestoreSize(line.Bounds, bounds)))
            .ToArray();
    }

    private static MemoryStream EnlargeLightText(MemoryStream image)
    {
        image.Position = 0;
        using var original = new Bitmap(image);
        using var scaled = new Bitmap(original.Width * 2, original.Height * 2, PixelFormat.Format24bppRgb);
        using var colors = new ImageAttributes();
        // Light glyphs on dark backgrounds become dark text on a clean white page.
        colors.SetColorMatrix(new ColorMatrix
        {
            Matrix00 = -1, Matrix11 = -1, Matrix22 = -1,
            Matrix40 = 1, Matrix41 = 1, Matrix42 = 1
        });
        colors.SetThreshold(0.6f);
        using (var graphics = Graphics.FromImage(scaled))
        {
            graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            graphics.DrawImage(original, new Rectangle(System.Drawing.Point.Empty, scaled.Size),
                0, 0, original.Width, original.Height, GraphicsUnit.Pixel, colors);
        }
        var result = new MemoryStream();
        scaled.Save(result, ImageFormat.Png);
        return result;
    }

    private static Int32Rect RestoreSize(Int32Rect box, Rectangle screen) =>
        new(screen.X + box.X / 2, screen.Y + box.Y / 2,
            (box.X + box.Width + 1) / 2 - box.X / 2,
            (box.Y + box.Height + 1) / 2 - box.Y / 2);

    private static string FindTesseract()
    {
        string? configuredPath = Environment.GetEnvironmentVariable(TesseractOverride);
        if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            if (!Path.IsPathFullyQualified(configuredPath) || !File.Exists(configuredPath))
            {
                throw new InvalidOperationException($"请将 {TesseractOverride} 设为有效的 tesseract.exe 完整路径。");
            }

            return configuredPath;
        }

        string bundled = Path.Combine(AppContext.BaseDirectory, "ocr", "tesseract.exe");
        if (File.Exists(bundled))
        {
            return bundled;
        }

        string initialized = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ScreenTranslate", "ocr", "tesseract.exe");
        if (File.Exists(initialized))
        {
            return initialized;
        }

        foreach (string directory in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            string path = directory.Trim().Trim('"');
            if (Path.IsPathFullyQualified(path))
            {
                string candidate = Path.Combine(path, "tesseract.exe");
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        string installed = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            "Tesseract-OCR", "tesseract.exe");
        if (File.Exists(installed))
        {
            return installed;
        }

        throw new InvalidOperationException($"找不到 Tesseract。请安装英文 OCR 组件，或设置 {TesseractOverride}。");
    }

    private static async Task<string> RecognizeImageAsync(string executable, MemoryStream image, bool japanese,
        CancellationToken token, bool separateBlocks = false)
    {
        token.ThrowIfCancellationRequested();

        var startInfo = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        // Keep short Japanese labels together on ordinary pages. Independently located
        // captions may switch languages between lines, so avoid a shared paragraph.
        string[] options = japanese
            ? ["-l", "jpn+eng", "--psm", separateBlocks ? "11" : "6", "-c", "textord_use_cjk_fp_model=1", "-c", "textord_noise_rejrows=0"]
            : ["-l", "eng", "--psm", "11"];
        string[] arguments = ["stdin", "stdout", .. options, "-c", "tessedit_create_tsv=1"];
        foreach (string argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        string dataDirectory = Path.Combine(Path.GetDirectoryName(executable)!, "tessdata");
        if (File.Exists(Path.Combine(dataDirectory, "eng.traineddata")))
        {
            if (japanese && !File.Exists(Path.Combine(dataDirectory, "jpn.traineddata")))
                throw new InvalidOperationException("缺少日文识别文件，请重新解压双语试用包。");
            startInfo.ArgumentList.Add("--tessdata-dir");
            startInfo.ArgumentList.Add(dataDirectory);
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));

        using var process = new Process { StartInfo = startInfo };
        try
        {
            process.Start();
        }
        catch (Win32Exception error)
        {
            throw new InvalidOperationException("无法启动 Tesseract，请检查 OCR 组件是否完整。", error);
        }

        Task<string> output = process.StandardOutput.ReadToEndAsync(timeout.Token);
        Task<string> diagnostic = process.StandardError.ReadToEndAsync(timeout.Token);
        try
        {
            await Task.WhenAll(WriteImageAsync(process.StandardInput, image, timeout.Token), output, diagnostic,
                process.WaitForExitAsync(timeout.Token)).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new TimeoutException("本次文字识别超过 30 秒，请重试。");
        }
        catch (IOException) when (process.HasExited && process.ExitCode != 0)
        {
            // A process that cannot load its English data may exit before consuming the image.
        }
        finally
        {
            if (!process.HasExited)
            {
                try
                {
                    process.Kill();
                }
                catch (InvalidOperationException) when (process.HasExited)
                {
                    // The process exited between the check and Kill.
                }
            }
        }

        token.ThrowIfCancellationRequested();
        // Tesseract can exit successfully after silently falling back to just one language.
        string details = await diagnostic.ConfigureAwait(false);
        if (details.Contains("Failed loading language", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("无法加载所需的文字识别语言，请检查试用包是否完整。");
        if (process.ExitCode != 0)
        {
            string message = details.Contains("eng.traineddata", StringComparison.OrdinalIgnoreCase)
                ? "Tesseract 无法加载英文 OCR 数据，请检查 tessdata 中是否有 eng.traineddata。"
                : $"Tesseract 识别失败（退出代码 {process.ExitCode}）。请检查 OCR 组件是否完整。";
            throw new InvalidOperationException(message);
        }

        return await output.ConfigureAwait(false);
    }

    private static async Task WriteImageAsync(StreamWriter input, MemoryStream image, CancellationToken token)
    {
        using (input)
        {
            image.Position = 0;
            await image.CopyToAsync(input.BaseStream, token).ConfigureAwait(false);
        }
    }

    private static bool IsCjk(char c) => c is >= '\u3000' and <= '\u30ff'
        or >= '\u3400' and <= '\u9fff' or >= '\uff61' and <= '\uff9f';

    private static bool NeedsSpace(char left, char right, int gap, int height)
    {
        if (IsCjk(left) && IsCjk(right)) return false;
        if ("?!,.:;)]".Contains(right) || "([".Contains(left)) return false;
        if (IsCjk(left) || IsCjk(right))
            return char.IsAsciiLetterOrDigit(left) || char.IsAsciiLetterOrDigit(right);
        const string joiners = "-+_./:";
        return gap > height / 5 || !(joiners.Contains(left) || joiners.Contains(right));
    }

    internal static IReadOnlyList<ScreenText> ReadTextLines(string output, Rectangle screen)
    {
        var lines = new List<ScreenText>();
        var text = new StringBuilder();
        Rectangle area = default;
        (string, string, string, string) previous = default;
        (string, string, string, string) rowKey = default;
        Rectangle rowBounds = default;
        (int index, string text)? weakKana = null;
        void FinishLine()
        {
            string value = text.ToString();
            // A single embedded kana can have zero confidence even inside a
            // recognized CJK span. It must never turn a Han-only label into Japanese.
            if (weakKana is { } kana && kana.index < value.Length && IsCjk(value[kana.index])
                && value.Any(c => c is >= '\u3041' and <= '\u3096'))
                value = value.Insert(kana.index, kana.text);
            weakKana = null;
            if (value.Any(c => char.IsAsciiLetter(c) || IsCjk(c) && char.IsLetter(c)))
                lines.Add(new ScreenText(value, new Int32Rect(area.X, area.Y, area.Width, area.Height)));
            text.Clear();
        }

        using var reader = new StringReader(output);
        string? row;
        while ((row = reader.ReadLine()) is not null)
        {
            string[] fields = row.Split('\t', 12);
            if (fields.Length != 12 || fields[0] is not ("4" or "5")
                || !int.TryParse(fields[6], out int x) || !int.TryParse(fields[7], out int y)
                || !int.TryParse(fields[8], out int width) || !int.TryParse(fields[9], out int height)
                || x < 0 || y < 0 || width <= 0 || height <= 0
                || width > screen.Width - x || height > screen.Height - y)
            {
                continue;
            }

            var key = (fields[1], fields[2], fields[3], fields[4]);
            var word = new Rectangle(screen.X + x, screen.Y + y, width, height);
            if (fields[0] == "4")
            {
                rowKey = key;
                rowBounds = word;
                continue;
            }
            if (string.IsNullOrWhiteSpace(fields[11])
                || !double.TryParse(fields[10], CultureInfo.InvariantCulture, out double confidence)
                || !double.IsFinite(confidence) || confidence < 0)
                continue;

            // Some CJK word boxes extend well past the line's ink. Use the parent
            // line as a limit, never as the width of a button sharing that row.
            if (key == rowKey && rowBounds.IntersectsWith(word))
                word.Intersect(rowBounds);
            string piece = fields[11].Trim();
            if (confidence < 30)
            {
                if (key == previous && text.Length > 0 && IsCjk(text[^1]) && area.Contains(word)
                    && piece.Length == 1 && piece[0] is >= '\u3041' and <= '\u3096')
                    weakKana ??= (text.Length, piece);
                continue;
            }
            int gap = word.Left - area.Right;
            int em = Math.Max(area.Height, word.Height);
            if (text.Length > 0 && (key != previous || gap > 1.5 * em)) FinishLine();

            if (text.Length > 0 && NeedsSpace(text[^1], piece[0], gap, em))
                text.Append(' ');
            area = text.Length == 0 ? word : Rectangle.Union(area, word);
            text.Append(piece);
            previous = key;
        }

        FinishLine();
        return lines;
    }
}
