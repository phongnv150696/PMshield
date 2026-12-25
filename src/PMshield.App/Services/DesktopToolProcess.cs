using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace PMshield.App.Services;

internal static class DesktopToolProcess
{
    internal static readonly string BackendDirectory = Path.Combine(AppContext.BaseDirectory, "Backend");
    internal static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    internal static string PowerShell => Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");

    internal static ProcessStartInfo Script(string script, params string[] arguments) =>
        Command(PowerShell, "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", Asset(script), arguments);

    internal static ProcessStartInfo Node(params string[] arguments)
    {
        var node = new[] { Path.Combine(BackendDirectory, "node.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "nodejs", "node.exe") }
            .FirstOrDefault(File.Exists);
        if (node is null)
            throw new InvalidOperationException("Cần Node.js 22 trở lên để chạy Winapp2 và PhotoRec. Không tìm thấy node.exe.");
        var info = Command(node, Asset("desktop-tools.js"), arguments);
        info.Environment.Remove("NODE_OPTIONS");
        info.Environment.Remove("NODE_PATH");
        return info;
    }

    internal static string Asset(string name)
    {
        string path = Path.Combine(BackendDirectory, name);
        return File.Exists(path) ? path : throw new FileNotFoundException($"Thiếu thành phần Backend: {name}.");
    }

    internal static async Task ReadAsync(ProcessStartInfo info, Action<string> onLine, TimeSpan timeout, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(timeout);
        CancellationToken ct = deadline.Token;
        ct.ThrowIfCancellationRequested();
        using Process process = Process.Start(info) ?? throw new InvalidOperationException("Không thể chạy công cụ.");
        using var stop = ct.Register(() => Stop(process));
        Task<string> stderr = process.StandardError.ReadToEndAsync(ct);
        try
        {
            while (await process.StandardOutput.ReadLineAsync(ct).ConfigureAwait(false) is string line)
                onLine(line);
            await process.WaitForExitAsync(ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            string error = await stderr.ConfigureAwait(false);
            if (process.ExitCode != 0)
                throw new InvalidOperationException($"Công cụ kết thúc với mã {process.ExitCode}. {error.Trim()}");
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new TimeoutException("Công cụ phản hồi quá lâu.");
        }
        finally
        {
            Stop(process);
        }
    }

    internal static void Stop(Process process)
    {
        try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
        catch (InvalidOperationException) { }
        catch (System.ComponentModel.Win32Exception) { }
    }

    private static ProcessStartInfo Command(string executable, params object[] arguments)
    {
        var info = new ProcessStartInfo(executable)
        {
            WorkingDirectory = BackendDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        foreach (object argument in arguments)
        {
            if (argument is string value) info.ArgumentList.Add(value);
            else foreach (string item in (string[])argument) info.ArgumentList.Add(item);
        }
        return info;
    }
}
