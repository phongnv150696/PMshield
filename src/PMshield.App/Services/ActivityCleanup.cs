using System.IO;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using PMshield.App.Models;

namespace PMshield.App.Services;

internal static class ActivityCleanup
{
    internal static bool IsAdministrator()
    {
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    internal static async Task<IReadOnlyList<ActivityEntry>> ScanAsync()
    {
        var output = new StringBuilder();
        await DesktopToolProcess.ReadAsync(DesktopToolProcess.Script("scanner.ps1", "-Type", "activity"),
            line => output.AppendLine(line), TimeSpan.FromSeconds(60), CancellationToken.None).ConfigureAwait(false);
        return JsonSerializer.Deserialize<List<ActivityEntry>>(output.ToString().Trim().TrimStart('\uFEFF'),
            DesktopToolProcess.JsonOptions) ?? [];
    }

    internal static IReadOnlyList<ActivityEntry> RemoveRecentEntries(IEnumerable<ActivityEntry> entries, string? directory = null)
    {
        directory ??= Environment.GetFolderPath(Environment.SpecialFolder.Recent);
        var removed = new List<ActivityEntry>();
        if (string.IsNullOrEmpty(directory)) return removed;

        foreach (ActivityEntry entry in entries)
        {
            if (entry.Shortcut is not { } shortcut || string.IsNullOrEmpty(shortcut.Name) ||
                shortcut.Name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                !string.Equals(Path.GetExtension(shortcut.Name), ".lnk", StringComparison.OrdinalIgnoreCase))
                continue;

            try
            {
                // The displayed path is the target. Only the shortcut in Recent is ever deleted.
                if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
                    break;

                var file = new FileInfo(Path.Combine(directory, shortcut.Name));
                if (!file.Exists || (file.Attributes & FileAttributes.ReparsePoint) != 0 ||
                    file.LastWriteTimeUtc.Ticks != shortcut.LastWriteUtcTicks ||
                    file.CreationTimeUtc.Ticks != shortcut.CreationUtcTicks || file.Length != shortcut.Length)
                    continue;

                file.Delete();
                removed.Add(entry);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return removed;
    }

    internal static async Task<Result> RunAsync(IEnumerable<string> options)
    {
        string directory = Directory.CreateTempSubdirectory("PMshield-activity-").FullName;
        try
        {
            string input = Path.Combine(directory, "options.json");
            string output = Path.Combine(directory, "result.json");
            await File.WriteAllTextAsync(input, JsonSerializer.Serialize(options.ToDictionary(name => name, _ => true)));
            await DesktopToolProcess.ReadAsync(DesktopToolProcess.Script("cleaner.ps1",
                "-Action", "Clean", "-OptionsJson", input, "-ResultJson", output),
                _ => { }, TimeSpan.FromMinutes(5), CancellationToken.None);
            return JsonSerializer.Deserialize<Result>(await File.ReadAllTextAsync(output), DesktopToolProcess.JsonOptions)
                ?? throw new InvalidDataException("Thiếu kết quả xử lý dấu vết.");
        }
        finally
        {
            try
            {
                File.Delete(Path.Combine(directory, "options.json"));
                File.Delete(Path.Combine(directory, "result.json"));
                Directory.Delete(directory);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    internal sealed record Result
    {
        public string Status { get; init; } = "";
        public string[] Errors { get; init; } = [];
    }
}
