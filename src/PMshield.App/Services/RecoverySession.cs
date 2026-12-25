using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Text.Json;

namespace PMshield.App.Services;

internal sealed class RecoverySession : IDisposable
{
    private string? _cacheDirectory;
    private string? _photoDirectory;
    private string? _recycleDirectory;

    internal string? PhotoDirectory => _photoDirectory;

    internal async Task ScanAsync(string drive, string category, string? photoFormat, bool wholeDrive, string? stagingParent,
        Action<FoundFile> found, Action<string> status, Func<Task<bool>> ensureLicensed, CancellationToken token)
    {
        Dispose();
        _photoDirectory = null;
        using var identity = WindowsIdentity.GetCurrent();
        _recycleDirectory = Path.Combine(drive, "$Recycle.Bin", identity.User!.Value);
        _cacheDirectory = photoFormat is null ? Directory.CreateTempSubdirectory("PMshield-recovery-").FullName : null;
        var scanner = DesktopToolProcess.Script("scanner.ps1", "-Type", "stream",
            "-TargetPath", drive, "-TargetName", category, "-ScanDepth", photoFormat is null ? "QUICK" : "DEEP",
            "-CarveDirectory", _cacheDirectory ?? "");
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await DesktopToolProcess.ReadAsync(scanner, line =>
        {
            if (line.StartsWith("STAGE:", StringComparison.Ordinal))
            {
                status(line[6..] switch
                {
                    "recycle" => "Đang đọc Thùng rác…",
                    "cache" => "Đang tìm ảnh trong bộ nhớ đệm…",
                    "recent" => "Đang tìm lối tắt đến tệp đã xóa…",
                    "journal" => "Đang đọc nhật ký NTFS…",
                    _ => "Đang quét…"
                });
            }
            else if (line.StartsWith("ITEM:", StringComparison.Ordinal))
            {
                var file = JsonSerializer.Deserialize<FoundFile>(line.AsSpan(5), DesktopToolProcess.JsonOptions);
                if (file is not null && (string.IsNullOrEmpty(file.PhysicalPath) || seen.Add(file.PhysicalPath)))
                    found(WithCopyState(file));
            }
        }, TimeSpan.FromMinutes(8), token);

        if (photoFormat is null) return;
        if (!await ensureLicensed())
            throw new InvalidOperationException("PhotoRec bị chặn do bản quyền.");
        token.ThrowIfCancellationRequested();
        status("Bước 2/2 · Đang quét sâu bằng PhotoRec…");
        if (stagingParent is null) throw new InvalidOperationException("Chưa chọn nơi làm việc của PhotoRec.");
        ValidatePhotoStaging(drive, stagingParent);
        _photoDirectory = Path.Combine(stagingParent, $"PMshield-PhotoRec-work-{Guid.NewGuid():N}");
        var photo = DesktopToolProcess.Node("photorec", drive, _photoDirectory, photoFormat, wholeDrive ? "whole" : "free");
        bool finished = false;
        await DesktopToolProcess.ReadAsync(photo, line =>
        {
            using var message = JsonDocument.Parse(line);
            var data = message.RootElement;
            if (data.TryGetProperty("item", out JsonElement item))
            {
                var file = item.Deserialize<FoundFile>(DesktopToolProcess.JsonOptions);
                if (file is not null && seen.Add(file.PhysicalPath))
                    found(WithCopyState(file));
            }
            else if (data.TryGetProperty("result", out JsonElement result))
            {
                if (!result.GetProperty("success").GetBoolean())
                    throw new InvalidOperationException(result.TryGetProperty("error", out var error)
                        ? error.GetString() : "PhotoRec chưa hoàn tất.");
                finished = true;
            }
            else if (data.TryGetProperty("error", out JsonElement error))
            {
                throw new InvalidOperationException(error.GetString());
            }
        }, TimeSpan.FromHours(3) + TimeSpan.FromMinutes(1), token);
        if (!finished) throw new IOException("PhotoRec không trả về kết quả kết thúc.");
    }

    internal static void ValidatePhotoStaging(string drive, string directory)
    {
        if (!ActivityCleanup.IsAdministrator())
            throw new InvalidOperationException("Quét sâu cần quyền quản trị. Hãy mở PMshield bằng Run as administrator.");
        DirectoryPath(directory);
        if (VolumeId(drive) == VolumeId(Path.GetPathRoot(directory)!))
            throw new IOException("Thư mục làm việc của PhotoRec phải nằm trên ổ đĩa khác ổ đang quét.");
        _ = DesktopToolProcess.Asset("testdisk\\photorec_win.exe");
        _ = DesktopToolProcess.Node();
    }

    internal async Task<string> CopyAsync(FoundFile file, string destination)
    {
        DirectoryPath(destination);
        if (_photoDirectory is not null && (IsUnder(Path.Combine(destination, "file"), _photoDirectory)))
            throw new IOException("Hãy lưu tệp bên ngoài thư mục làm việc PhotoRec.");
        string name = file.Name;
        if (name.Length == 0 || name != Path.GetFileName(name) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            name.EndsWith('.') || name.EndsWith(' ') || name is "." or ".." ||
            IsReservedName(Path.GetFileNameWithoutExtension(name).Split('.')[0]))
            throw new IOException("Tên tệp không hợp lệ trên Windows.");

        using var source = OpenSource(file);
        string target = Path.Combine(destination, name);
        for (int n = 0; n < 1000; n++)
        {
            if (n != 0)
                target = Path.Combine(destination, $"{Path.GetFileNameWithoutExtension(name)} ({n}){Path.GetExtension(name)}");
            FileStream output;
            try
            {
                output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous);
            }
            catch (IOException) when (File.Exists(target) || Directory.Exists(target)) { continue; }
            try
            {
                await using (output)
                    await source.CopyToAsync(output).ConfigureAwait(false);
                return target;
            }
            catch
            {
                try { File.Delete(target); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                throw;
            }
        }
        throw new IOException("Có quá nhiều tệp trùng tên ở thư mục đích.");
    }

    internal FileStream OpenSource(FoundFile file)
    {
        if (!file.CanCopy || !CanCopy(file) || File.GetLastWriteTimeUtc(file.PhysicalPath) != file.SourceLastWriteUtc)
            throw new IOException("Tệp nguồn đã thay đổi, không còn khả dụng hoặc chỉ còn dấu vết.");

        return new FileStream(file.PhysicalPath, FileMode.Open, FileAccess.Read, FileShare.Read,
            81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
    }

    private FoundFile WithCopyState(FoundFile file)
    {
        if (!CanCopy(file)) return file;
        file = file with { CanCopy = true, SourceLastWriteUtc = File.GetLastWriteTimeUtc(file.PhysicalPath) };
        try
        {
            var stamp = RecoveryErase.Capture(file.PhysicalPath);
            if (stamp is null || stamp.Written != file.SourceLastWriteUtc.ToFileTimeUtc()) return file;

            string? companion = RecycleCompanion(file);
            return file with
            {
                EraseStamp = stamp,
                CompanionStamp = companion is null ? null : RecoveryErase.Capture(companion, optional: true),
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return file;
        }
    }

    internal void Erase(FoundFile file)
    {
        if (file.EraseStamp is not { } stamp || !CanCopy(file))
            throw new IOException("Tệp không còn khả dụng để xóa. Hãy quét lại.");

        string? companion = RecycleCompanion(file);
        if (companion is not null && file.CompanionStamp is null && File.Exists(companion))
            throw new IOException("Chỉ mục Thùng rác đã thay đổi. Hãy quét lại.");

        RecoveryErase.Erase(file.PhysicalPath, stamp, companion, file.CompanionStamp);
    }

    private static string? RecycleCompanion(FoundFile file) => file.Source == "RECYCLE"
        ? Path.Combine(Path.GetDirectoryName(file.PhysicalPath)!, "$I" + Path.GetFileName(file.PhysicalPath)[2..])
        : null;

    private bool CanCopy(FoundFile file)
    {
        try
        {
            if (!Path.IsPathFullyQualified(file.PhysicalPath)) return false;
            string path = Path.GetFullPath(file.PhysicalPath);
            if (file.Source switch
            {
                "RECYCLE" => _recycleDirectory is not null &&
                    string.Equals(Path.GetDirectoryName(path), _recycleDirectory, StringComparison.OrdinalIgnoreCase)
                    && Path.GetFileName(path).StartsWith("$R", StringComparison.OrdinalIgnoreCase),
                "CARVE" => IsUnder(path, _cacheDirectory),
                "PHOTOREC" => IsUnder(path, _photoDirectory),
                _ => false
            })
            {
                if ((File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0) return false;
                DirectoryPath(Path.GetDirectoryName(path)!);
                return true;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }
        return false;
    }

    private static bool IsUnder(string path, string? directory) =>
        directory is not null && path.StartsWith(Path.TrimEndingDirectorySeparator(directory) + "\\", StringComparison.OrdinalIgnoreCase);

    private static bool IsReservedName(string stem)
    {
        string name = stem.TrimEnd().ToUpperInvariant();
        return name is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$" ||
            name.Length == 4 && (name.StartsWith("COM") || name.StartsWith("LPT")) && "0123456789¹²³".Contains(name[3]);
    }

    internal static void DirectoryPath(string path)
    {
        string full = Path.GetFullPath(path);
        if (full.Length < 3 || !char.IsAsciiLetter(full[0]) || full[1] != ':' || full[2] != '\\')
            throw new IOException("Hãy chọn thư mục trên một ổ đĩa cục bộ.");
        for (DirectoryInfo? dir = new(full); dir is not null; dir = dir.Parent)
        {
            if ((File.GetAttributes(dir.FullName) & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != FileAttributes.Directory)
                throw new IOException("Đường dẫn đi qua liên kết hoặc không phải thư mục.");
        }
    }

    internal static string VolumeId(string root)
    {
        var name = new StringBuilder(128);
        if (!GetVolumeNameForVolumeMountPoint(root, name, name.Capacity))
            throw new IOException("Không xác định được ổ đĩa. Hãy chọn một ổ cục bộ được gắn ký tự ổ đĩa.");
        return name.ToString().ToUpperInvariant();
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVolumeNameForVolumeMountPoint(string mountPoint, StringBuilder volumeName, int bufferLength);

    public void Dispose()
    {
        if (_cacheDirectory is null) return;
        try { Directory.Delete(_cacheDirectory, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        _cacheDirectory = null;
    }

    internal sealed record FoundFile
    {
        public string Name { get; init; } = "";
        public string Source { get; init; } = "";
        public string PhysicalPath { get; init; } = "";
        public string OriginalFolder { get; init; } = "";
        public string DateModified { get; init; } = "";
        public string Type { get; init; } = "";
        public long Size { get; init; }
        public string FormattedSize { get; init; } = "";
        public string ScanLayer { get; init; } = "";
        public bool CanCopy { get; init; }
        internal DateTime SourceLastWriteUtc { get; init; }
        internal RecoveryErase.Stamp? EraseStamp { get; init; }
        internal RecoveryErase.Stamp? CompanionStamp { get; init; }
    }
}
