using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace ScreenTranslate.DialogueLab;

internal sealed class LocalTranslator : IDisposable
{
    private readonly SemaphoreSlim serial = new(1, 1);
    private readonly CancellationTokenSource shutdown = new();
    private readonly object sync = new();
    private Process? server;
    private HttpClient? client;

    // On moving content start loading in parallel with the first OCR pass.
    // Share the same lock as inference so the server is ready before its first request.
    internal async Task WarmAsync(CancellationToken token)
    {
        using var request = CancellationTokenSource.CreateLinkedTokenSource(token, shutdown.Token);
        await serial.WaitAsync(request.Token).ConfigureAwait(false);
        try
        {
            await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
            request.CancelAfter(TimeSpan.FromSeconds(30));
            await GetClientAsync(request.Token);
        }
        catch
        {
            lock (sync) Stop();
            throw;
        }
        finally { serial.Release(); }
    }

    internal async Task<string> TranslateAsync(string source, string previous, CancellationToken token,
        bool dialogue = false)
    {
        using var request = CancellationTokenSource.CreateLinkedTokenSource(token, shutdown.Token);
        await serial.WaitAsync(request.Token).ConfigureAwait(false);
        var ready = false;
        try
        {
            // Process.Start can take noticeable time on first launch. Keep it off the WPF thread.
            await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
            request.CancelAfter(TimeSpan.FromSeconds(30));
            var http = await GetClientAsync(request.Token);
            ready = true;
            request.CancelAfter(TimeSpan.FromSeconds(30));
            var prompt = Prompt(source, previous, dialogue);
            var body = new
            {
                temperature = 0.7, top_p = 0.6, top_k = 20, repeat_penalty = 1.05,
                seed = 20261215, max_tokens = 128, stream = false, cache_prompt = false,
                messages = new[] { new { role = "user", content = prompt } }
            };
            using var response = await http.PostAsJsonAsync("/v1/chat/completions", body, request.Token);
            response.EnsureSuccessStatusCode();
            var result = await response.Content.ReadFromJsonAsync<JsonElement>(request.Token);
            var text = result.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString();
            request.Token.ThrowIfCancellationRequested();
            return !string.IsNullOrWhiteSpace(text) ? text : throw new JsonException();
        }
        catch (Exception ex)
        {
            lock (sync) Stop();
            token.ThrowIfCancellationRequested();
            if (shutdown.IsCancellationRequested) throw new OperationCanceledException();
            if (ex is OperationCanceledException) throw new TimeoutException("本地翻译超时，请重试。");
            throw new InvalidOperationException(ready
                ? "本地翻译失败，请重试。"
                : "本地引擎启动失败，请检查引擎和模型文件是否完整。", ex);
        }
        finally
        {
            serial.Release();
        }
    }

    // Restrict the hint to one complete Japanese request. In particular,
    // つないで can mean "connect" or "hold hands", not a negative request.
    internal static bool IsTemporaryRequest(string source) => Regex.IsMatch(source,
        @"\Aまだ(?!まだ)[ぁ-ゖァ-ヺー々\u3400-\u9fff]{1,48}(?<!つ)ないで(?:ね|よ|くれ|ください|ほしい)?[。！!]\z");

    private static string Prompt(string source, string previous, bool dialogue)
    {
        if (!string.IsNullOrEmpty(previous))
            return $"【背景信息】\n{previous}\n\n请结合背景信息将以下文本翻译为简体中文。\n\n【待翻译文本】\n{source}";
        if (dialogue && IsTemporaryRequest(source))
            return $"将以下日语游戏对白翻译为自然的简体中文，用“先别”表达暂时不要做某事的意思。只输出译文。\n\n{source}";
        return dialogue
            ? $"将以下游戏对白翻译为自然口语化的简体中文，只输出译文：\n\n{source}"
            : $"将以下文本翻译为简体中文，注意只需要输出翻译后的结果，不要额外解释：\n\n{source}";
    }

    private async Task<HttpClient> GetClientAsync(CancellationToken token)
    {
        Process process;
        HttpClient http;
        lock (sync)
        {
            token.ThrowIfCancellationRequested();
            if (server is { HasExited: false } && client != null) return client;
            Stop();

            var engine = Path.Combine(AppContext.BaseDirectory, "engine");
            var model = Path.Combine(engine, "Hy-MT2-1.8B-Q4_K_M.gguf");
            if (!File.Exists(model)) throw new FileNotFoundException();
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            var key = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
            var threads = Environment.ProcessorCount < 4 ? "2" : "4";
            var start = new ProcessStartInfo(Path.Combine(engine, "llama-server.exe"))
            {
                WorkingDirectory = engine,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                ArgumentList =
                {
                    "-m", model, "--offline", "--no-webui", "--device", "none", "--no-cache-prompt",
                    "--host", "127.0.0.1", "--port", port.ToString(), "-np", "1", "-c", "512",
                    "-t", threads, "-tb", threads, "--jinja", "--no-repack", "-b", "128", "-ub", "64",
                    "--cache-ram", "0"
                }
            };
            // Ignore system-wide llama settings, including external services and log paths.
            foreach (var name in start.Environment.Keys.Where(k => k.StartsWith("LLAMA_", StringComparison.OrdinalIgnoreCase)).ToArray())
                start.Environment.Remove(name);
            start.Environment["LLAMA_API_KEY"] = key;
            http = client = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false })
            {
                BaseAddress = new Uri($"http://127.0.0.1:{port}")
            };
            http.DefaultRequestHeaders.Authorization = new("Bearer", key);
            listener.Stop();
            process = server = Process.Start(start) ?? throw new InvalidOperationException();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
        }

        while (!process.HasExited)
        {
            await Task.Delay(50, token);
            try
            {
                var health = await http.GetFromJsonAsync<JsonElement>("/health", token);
                if (health.GetProperty("status").GetString() == "ok") return http;
            }
            catch (HttpRequestException ex) when (ex.StatusCode is null or HttpStatusCode.ServiceUnavailable)
            {
                // The listener starts before the model has finished loading.
            }
        }
        throw new InvalidOperationException();
    }

    private void Stop()
    {
        client?.Dispose();
        client = null;
        if (server == null) return;
        using var process = server;
        server = null;
        if (process.HasExited) return;
        try
        {
            process.Kill(entireProcessTree: true);
            process.WaitForExit(1000);
        }
        catch (Exception) when (process.HasExited)
        {
            // The server may have exited between the check and Kill.
        }
    }

    public void Dispose()
    {
        lock (sync)
        {
            if (shutdown.IsCancellationRequested) return;
            shutdown.Cancel();
            Stop();
            shutdown.Dispose();
        }
    }
}
