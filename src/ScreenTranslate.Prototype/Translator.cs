using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace ScreenTranslate.Prototype;

internal static class Translator
{
    internal static bool SupportsJapanese => File.Exists(Path.Combine(
        AppContext.BaseDirectory, "translation-runtime", "model", "sentencepiece.bpe.model"));

    internal static async Task<IReadOnlyList<string>> TranslateAsync(
        IReadOnlyList<string> texts,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (texts.Count == 0)
        {
            return [];
        }

        var (runtimeDirectory, scriptPath) = FindRuntime();
        var startInfo = new ProcessStartInfo(Path.Combine(runtimeDirectory, "python.exe"))
        {
            WorkingDirectory = runtimeDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            StandardOutputEncoding = Encoding.UTF8,
        };
        startInfo.ArgumentList.Add("-X");
        startInfo.ArgumentList.Add("utf8");
        startInfo.ArgumentList.Add(scriptPath);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(45));
        using var process = StartWorker(startInfo);
        try
        {
            var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var error = process.StandardError.BaseStream.CopyToAsync(Stream.Null, timeout.Token);
            var exited = process.WaitForExitAsync(timeout.Token);
            var input = SendInputAsync(process, texts, timeout.Token);
            await Task.WhenAll(output, error, exited, input).ConfigureAwait(false);

            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException("本地翻译引擎运行失败。请检查离线翻译组件和 Visual C++ x64 运行库。");
            }

            var translations = JsonSerializer.Deserialize<string[]>(await output.ConfigureAwait(false));
            if (translations is null || translations.Length != texts.Count)
            {
                throw new InvalidOperationException("本地翻译引擎返回了不完整的结果。");
            }

            return translations;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new TimeoutException("本地翻译超时，请重试。");
        }
        catch (IOException exception)
        {
            token.ThrowIfCancellationRequested();
            throw new InvalidOperationException("无法与本地翻译引擎通信。请检查离线翻译组件和 Visual C++ x64 运行库。", exception);
        }
        catch (JsonException exception)
        {
            throw new InvalidOperationException("本地翻译引擎返回了无效的结果。", exception);
        }
        finally
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill();
                }
            }
            catch (InvalidOperationException)
            {
                // The worker may already have exited.
            }
        }
    }

    private static Process StartWorker(ProcessStartInfo startInfo)
    {
        try
        {
            return Process.Start(startInfo)
                ?? throw new InvalidOperationException("无法启动本地翻译引擎。");
        }
        catch (Win32Exception exception)
        {
            throw new InvalidOperationException("无法启动本地翻译引擎。请检查离线翻译组件是否完整。", exception);
        }
    }

    private static async Task SendInputAsync(Process process, IReadOnlyList<string> texts, CancellationToken token)
    {
        using var input = process.StandardInput;
        await JsonSerializer.SerializeAsync(input.BaseStream, texts, cancellationToken: token).ConfigureAwait(false);
    }

    private static (string RuntimeDirectory, string ScriptPath) FindRuntime()
    {
        var appDirectory = AppContext.BaseDirectory;
        var bundledRuntime = Path.Combine(appDirectory, "translation-runtime");
        var bundledScript = Path.Combine(appDirectory, "tools", "translate.py");
        if (File.Exists(Path.Combine(bundledRuntime, "python.exe")) && File.Exists(bundledScript))
        {
            return (bundledRuntime, bundledScript);
        }

#if DEBUG
        var repositoryPath = Environment.GetEnvironmentVariable("SCREEN_TRANSLATE_DEV_ROOT");
        if (!string.IsNullOrWhiteSpace(repositoryPath) && Path.IsPathFullyQualified(repositoryPath))
        {
            var runtimeDirectory = Path.Combine(repositoryPath, "artifacts", "translation-runtime");
            var scriptPath = Path.Combine(repositoryPath, "tools", "translate.py");
            if (File.Exists(Path.Combine(runtimeDirectory, "python.exe")) && File.Exists(scriptPath))
            {
                return (runtimeDirectory, scriptPath);
            }
        }
#endif

        throw new InvalidOperationException("找不到离线翻译组件。请重新解压完整的发布包，或从源码运行 tools/setup-translation.ps1。");
    }
}
