using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace PMshield.App.Services;

internal static class RecoveryErase
{
    private const uint ReadAttributes = 0x80;
    private const uint WriteAndDelete = 0xC0010000;
    private const uint OpenExisting = 3;
    private const uint OpenReparsePoint = 0x00200000;
    private const int FileDispositionInfo = 4;
    private const int FileStreamInfo = 7;
    private const FileAttributes Unsupported = FileAttributes.Directory | FileAttributes.ReparsePoint |
        FileAttributes.ReadOnly | FileAttributes.Offline | FileAttributes.Compressed | FileAttributes.SparseFile |
        FileAttributes.Encrypted | FileAttributes.Device;

    internal sealed record Stamp(uint Volume, ulong Id, long Length, long Written, long Created);

    internal static Stamp? Capture(string path, bool optional = false)
    {
        ValidatePath(path);
        using var handle = CreateFileW(path, ReadAttributes, FileShare.ReadWrite | FileShare.Delete,
            IntPtr.Zero, OpenExisting, OpenReparsePoint, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            int error = Marshal.GetLastWin32Error();
            if (optional && error == 2) return null;
            throw new IOException($"Không mở được tệp: {new Win32Exception(error).Message}");
        }
        return ReadStamp(handle);
    }

    internal static void Erase(string path, Stamp expected, string? companionPath, Stamp? companionStamp)
    {
        using var content = OpenForErase(path, expected);
        // Giữ cả hai handle để Windows không thể thay tệp trong khi ghi đè.
        using var companion = companionStamp is null ? null : OpenForErase(companionPath!, companionStamp);
        OverwriteAndDelete(content, expected.Length);
        if (companion is not null)
        {
            try { OverwriteAndDelete(companion, companionStamp!.Length); }
            catch (IOException ex)
            {
                throw new IOException("Đã xóa nội dung tệp nhưng chưa xóa được chỉ mục Thùng rác.", ex);
            }
        }
    }

    private static FileStream OpenForErase(string path, Stamp expected)
    {
        ValidatePath(path);
        var handle = CreateFileW(path, WriteAndDelete, FileShare.None, IntPtr.Zero,
            OpenExisting, OpenReparsePoint, IntPtr.Zero);
        try
        {
            if (handle.IsInvalid) throw LastError("Không mở được tệp để xóa");
            RequirePath(handle, path);
            if (ReadStamp(handle) != expected)
                throw new IOException("Tệp đã thay đổi sau khi quét. Hãy quét lại.");
            RequireSingleStream(handle);
            return new FileStream(handle, FileAccess.Write);
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    private static void ValidatePath(string path)
    {
        if (path.Length < 4 || !char.IsAsciiLetter(path[0]) || path[1] != ':' || path[2] != '\\' ||
            path.IndexOf(':', 2) >= 0 || !string.Equals(Path.GetFullPath(path), path, StringComparison.OrdinalIgnoreCase))
            throw new IOException("Đường dẫn tệp không hợp lệ hoặc không nằm trên ổ đĩa cục bộ.");
    }

    internal static void RequirePath(SafeFileHandle handle, string path)
    {
        var finalPath = new StringBuilder(512);
        uint length = GetFinalPathNameByHandleW(handle, finalPath, (uint)finalPath.Capacity, 0);
        if (length >= finalPath.Capacity && length < 32768)
        {
            finalPath.EnsureCapacity((int)length + 1);
            length = GetFinalPathNameByHandleW(handle, finalPath, (uint)finalPath.Capacity, 0);
        }
        if (length == 0 || length >= finalPath.Capacity ||
            !string.Equals(finalPath.ToString(), @"\\?\" + path, StringComparison.OrdinalIgnoreCase))
            throw new IOException("Đường dẫn thực của tệp không còn khớp. Hãy quét lại hoặc chọn ổ khác.");
    }

    private static Stamp ReadStamp(SafeFileHandle handle)
    {
        if (!GetFileInformationByHandle(handle, out var info))
            throw LastError("Không kiểm tra được tệp");
        if ((info.Attributes & Unsupported) != 0 || info.Links != 1)
            throw new IOException("Không ghi đè tệp đặc biệt, tệp chỉ đọc hoặc tệp có nhiều liên kết.");
        return new Stamp(info.Volume, Combine(info.IndexHigh, info.IndexLow),
            (long)Combine(info.SizeHigh, info.SizeLow), FileTime(info.Written), FileTime(info.Created));
    }

    private static void RequireSingleStream(SafeFileHandle handle)
    {
        var buffer = new byte[4096];
        if (GetFileInformationByHandleEx(handle, FileStreamInfo, buffer, (uint)buffer.Length))
        {
            if (BitConverter.ToInt32(buffer, 0) == 0) return;
            throw new IOException("Không ghi đè tệp có nhiều luồng dữ liệu.");
        }

        int error = Marshal.GetLastWin32Error();
        // Các hệ tệp không hỗ trợ luồng dữ liệu bổ sung có thể trả về lỗi này.
        if (error is not (1 or 50))
            throw new IOException($"Không kiểm tra được luồng dữ liệu của tệp: {new Win32Exception(error).Message}");
    }

    private static void OverwriteAndDelete(FileStream stream, long length)
    {
        if (length > 0)
        {
            var buffer = new byte[(int)Math.Min(length, 1024 * 1024)];
            long remaining = length;
            while (remaining > 0)
            {
                Span<byte> block = buffer.AsSpan(0, (int)Math.Min(remaining, buffer.Length));
                RandomNumberGenerator.Fill(block);
                stream.Write(block);
                remaining -= block.Length;
            }
            stream.Flush(flushToDisk: true);
        }
        byte delete = 1;
        if (!SetFileInformationByHandle(stream.SafeFileHandle, FileDispositionInfo, ref delete, 1))
            throw LastError("Không thể xóa tệp đã ghi đè");
    }

    private static ulong Combine(uint high, uint low) => ((ulong)high << 32) | low;
    private static long FileTime(System.Runtime.InteropServices.ComTypes.FILETIME value) =>
        (long)Combine((uint)value.dwHighDateTime, (uint)value.dwLowDateTime);
    private static IOException LastError(string message) => new($"{message}: {new Win32Exception(Marshal.GetLastWin32Error()).Message}");

    [StructLayout(LayoutKind.Sequential)]
    private struct FileInformation
    {
        public FileAttributes Attributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME Created, Accessed, Written;
        public uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, FileShare share,
        IntPtr securityAttributes, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern uint GetFinalPathNameByHandleW(SafeFileHandle handle, StringBuilder path, uint length, uint flags);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out FileInformation data);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle handle, int infoClass, [Out] byte[] data, uint length);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle handle, int infoClass, ref byte data, uint length);
}
