using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace PMshield.App.Services;

internal sealed class Winapp2Session : IDisposable
{
    private readonly string _dataDirectory;
    private Process? _process;
    private Task<string>? _stderr;

    internal Winapp2Session(string dataDirectory) => _dataDirectory = dataDirectory;

    internal async Task<T> CallAsync<T>(string method, object[] args, Action<JsonElement>? progress, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromMinutes(10));
        CancellationToken ct = deadline.Token;
        try
        {
            ct.ThrowIfCancellationRequested();
            Process process = GetProcess();
            string request = JsonSerializer.Serialize(new Dictionary<string, object?>
            {
                ["method"] = method,
                ["args"] = args,
            }, DesktopToolProcess.JsonOptions);
            await process.StandardInput.WriteLineAsync(request.AsMemory(), ct).ConfigureAwait(false);
            while (await process.StandardOutput.ReadLineAsync(ct).ConfigureAwait(false) is string line)
            {
                using JsonDocument json = JsonDocument.Parse(line);
                if (json.RootElement.TryGetProperty("progress", out JsonElement update))
                    progress?.Invoke(update);
                else if (json.RootElement.TryGetProperty("result", out JsonElement result))
                    return result.Deserialize<T>(DesktopToolProcess.JsonOptions)
                        ?? throw new InvalidDataException("Thiếu kết quả Winapp2.");
                else if (json.RootElement.TryGetProperty("error", out JsonElement error))
                    throw new InvalidOperationException(error.GetString());
            }

            string details = _stderr is null ? "" : await _stderr.WaitAsync(ct).ConfigureAwait(false);
            throw new InvalidOperationException($"Winapp2 ngừng phản hồi. {details.Trim()}");
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            Dispose();
            throw new TimeoutException("Winapp2 phản hồi quá lâu.");
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private Process GetProcess()
    {
        if (_process is { HasExited: false }) return _process;
        Dispose();
        var info = DesktopToolProcess.Node("cleaner", _dataDirectory);
        info.RedirectStandardInput = true;
        info.StandardInputEncoding = new UTF8Encoding(false);
        _process = Process.Start(info) ?? throw new InvalidOperationException("Không thể mở engine Winapp2.");
        _stderr = _process.StandardError.ReadToEndAsync();
        return _process;
    }

    public void Dispose()
    {
        if (_process is null) return;
        DesktopToolProcess.Stop(_process);
        _process.Dispose();
        _process = null;
        _stderr = null;
    }
}
