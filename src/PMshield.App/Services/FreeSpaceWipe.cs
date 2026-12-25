using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;

namespace PMshield.App.Services;

internal sealed record FreeSpaceWipe(string Root, string Volume, string WorkDirectory, long Reserve, long BytesToWrite)
{
    internal static FreeSpaceWipe Prepare(string root)
    {
        var drive = GetDrive(root);
        string volume = RecoverySession.VolumeId(root);
        // Chừa dung lượng cho Windows, ứng dụng khác và sai số cấp phát.
        long reserve = Math.Clamp(drive.TotalSize / 100, 1L << 30, 8L << 30);
        long target = Available(drive) - reserve;
        if (target <= 0) throw new IOException("Ổ đĩa không đủ dung lượng trống sau khi chừa phần dự phòng.");

        string directory = Path.GetFullPath(Path.GetTempPath());
        if (!string.Equals(Path.GetPathRoot(directory), root, StringComparison.OrdinalIgnoreCase))
            directory = root;
        RecoverySession.DirectoryPath(directory);
        return new FreeSpaceWipe(root, volume, directory, reserve, target);
    }

    internal Result Run(Action<long> report, CancellationToken token)
    {
        string mutexName = @"Global\PMshield-free-space-" + Volume.TrimEnd('\\').Split('\\')[^1];
        using var gate = new Mutex(false, mutexName);
        bool entered;
        try { entered = gate.WaitOne(0); }
        catch (AbandonedMutexException) { entered = true; }
        if (!entered) throw new IOException("Ổ này đang được làm sạch trong một phiên PMshield khác.");
        try { return WriteFreeSpace(report, token); }
        finally { gate.ReleaseMutex(); }
    }

    private Result WriteFreeSpace(Action<long> report, CancellationToken token)
    {
        if (token.IsCancellationRequested) return new Result(0, true);
        var drive = GetDrive(Root);
        if (!string.Equals(Volume, RecoverySession.VolumeId(Root), StringComparison.OrdinalIgnoreCase))
            throw new IOException("Ổ đĩa đã thay đổi sau khi xác nhận.");
        RecoverySession.DirectoryPath(WorkDirectory);
        if (Available(drive) <= Reserve) throw new IOException("Dung lượng trống đã giảm sau khi xác nhận.");

        string path = Path.Combine(WorkDirectory, $".PMshield-wipe-{Guid.NewGuid():N}.tmp");
        using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None,
            bufferSize: 1, FileOptions.DeleteOnClose | FileOptions.SequentialScan);
        RecoveryErase.RequirePath(output.SafeFileHandle, path);
        if ((File.GetAttributes(output.SafeFileHandle) &
            (FileAttributes.Compressed | FileAttributes.SparseFile | FileAttributes.Encrypted | FileAttributes.ReparsePoint)) != 0)
            throw new IOException("Thư mục làm việc tạo tệp nén, mã hóa hoặc cấp phát thưa. Không thể dùng để ghi đè vùng trống.");

        var buffer = new byte[4 * 1024 * 1024];
        var elapsed = Stopwatch.StartNew();
        long written = 0;
        while (written < BytesToWrite && !token.IsCancellationRequested)
        {
            long remaining = Math.Min(BytesToWrite - written, Available(drive) - Reserve);
            if (remaining <= 0) break;

            Span<byte> block = buffer.AsSpan(0, (int)Math.Min(buffer.Length, remaining));
            RandomNumberGenerator.Fill(block);
            output.Write(block);
            written += block.Length;
            if (written == block.Length || elapsed.ElapsedMilliseconds >= 250)
            {
                report(written);
                elapsed.Restart();
            }
        }
        if (written > 0) output.Flush(flushToDisk: true);
        return new Result(written, written < BytesToWrite && token.IsCancellationRequested);
    }

    private static long Available(DriveInfo drive) => Math.Min(drive.AvailableFreeSpace, drive.TotalFreeSpace);

    private static DriveInfo GetDrive(string root)
    {
        if (root.Length != 3 || !char.IsAsciiLetter(root[0]) || root[1] != ':' || root[2] != '\\')
            throw new IOException("Hãy chọn một ổ đĩa cục bộ có ký tự ổ.");
        var drive = new DriveInfo(root);
        if (drive.DriveType is not (DriveType.Fixed or DriveType.Removable) || !drive.IsReady)
            throw new IOException("Ổ đĩa đã ngắt kết nối hoặc không hỗ trợ làm sạch vùng trống.");
        return drive;
    }

    internal readonly record struct Result(long Written, bool Cancelled);
}
