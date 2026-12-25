using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using PMshield.App.Models;

namespace PMshield.App.Services;

/// <summary>
/// Bản quyền và kích hoạt, tương thích hoàn toàn với licensing.js của bản Electron:
/// - Dùng thử 30 ngày theo mã máy (SHA-256 của MachineGuid).
/// - Mã kích hoạt PM1-... ký Ed25519, dùng chung khóa công khai với bản Electron.
/// - Lưu trial.json, activation.key, seen-YYYY... trong %ProgramData%\PMshield.
/// </summary>
public sealed class LicenseService
{
    public const string InvalidKeyMessage = "Mã kích hoạt không hợp lệ hoặc dành cho máy khác.";
    public const string StorageErrorMessage = "Không thể lưu hoặc đọc trạng thái kích hoạt. Hãy liên hệ quản trị viên.";

    private const int TrialDays = 30;
    private const long DayMs = 86_400_000;
    private const long MaxSafeInteger = 9_007_199_254_740_991;
    private const int AlreadyExistsError = 183;
    private const int FileExistsError = 80;

    private static readonly Regex KeyPattern =
        new(@"\APM1-[A-Za-z0-9_-]{86}\z", RegexOptions.CultureInvariant);

    private static readonly Regex SeenPattern =
        new(@"\Aseen-(\d{1,8})\z", RegexOptions.CultureInvariant);

    private static readonly Regex MachineGuidPattern =
        new(@"\A[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}\z",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly UTF8Encoding Utf8NoBom = new(false);
    private static readonly JsonSerializerOptions JsonOptions = new();

    private readonly string _directory;
    private readonly string _trialFile;
    private readonly string _activationFile;
    private readonly byte[] _publicKey;
    private readonly Func<string> _machineIdProvider;
    private readonly Func<long> _wallClockMs;
    private readonly Func<long> _monotonicMs;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private string? _machineId;
    private long _lastSeen;
    private long _monotonicAt;

    public LicenseService()
        : this(
            DefaultDirectory(),
            LoadDefaultPublicKey(),
            ReadMachineGuid,
            () => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            () => Environment.TickCount64)
    {
    }

    internal LicenseService(
        string directory,
        byte[] publicKey,
        Func<string> machineIdProvider,
        Func<long> wallClockMs,
        Func<long> monotonicMs)
    {
        if (publicKey.Length != 32) throw new ArgumentException("Khóa công khai Ed25519 phải dài 32 byte.", nameof(publicKey));

        _directory = directory;
        _trialFile = Path.Combine(directory, "trial.json");
        _activationFile = Path.Combine(directory, "activation.key");
        _publicKey = publicKey.ToArray();
        _machineIdProvider = machineIdProvider;
        _wallClockMs = wallClockMs;
        _monotonicMs = monotonicMs;
        _lastSeen = 0;
        _monotonicAt = _monotonicMs();
    }

    public static string DefaultDirectory()
    {
#if DEBUG
        // Chỉ có trong bản Debug để bộ kiểm thử dùng thư mục tạm, không đụng trạng thái thật.
        string? overrideDirectory = Environment.GetEnvironmentVariable("PMSHIELD_LICENSE_DIR");
        if (!string.IsNullOrWhiteSpace(overrideDirectory)) return overrideDirectory;
#endif
        string programData = Environment.GetEnvironmentVariable("ProgramData") is { Length: > 0 } value
            ? value
            : @"C:\ProgramData";
        return Path.Combine(programData, "PMshield");
    }

    public string DirectoryPath => _directory;

    /// <summary>Đọc mã máy (đã lưu đệm). Dùng cho nút “Sao chép mã”.</summary>
    public Task<string> GetMachineIdAsync()
    {
        if (_machineId is not null) return Task.FromResult(_machineId);
        try
        {
            _machineId = _machineIdProvider();
            return Task.FromResult(_machineId);
        }
        catch (Exception ex)
        {
            return Task.FromException<string>(ex);
        }
    }

    public async Task<LicenseStatus> GetStatusAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            return await GetStatusCoreAsync().ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<LicenseActivationResult> ActivateAsync(string? key)
    {
        if (key is null || key.Length > 120) return new LicenseActivationResult { Message = InvalidKeyMessage };

        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            string? id = null;
            try
            {
                id = await GetMachineIdAsync().ConfigureAwait(false);
                string normalized = key.Trim();
                if (!ValidKey(normalized, id)) return new LicenseActivationResult { Message = InvalidKeyMessage };
                await OpenDirectoryAsync().ConfigureAwait(false);
                await PublishAsync(_activationFile, normalized).ConfigureAwait(false);
                if (!ValidKey(await ReadOptionalAsync(_activationFile).ConfigureAwait(false), id))
                {
                    return new LicenseActivationResult { Message = StorageErrorMessage };
                }
                return new LicenseActivationResult
                {
                    Status = new LicenseStatus { State = LicenseStates.Active, MachineId = id },
                };
            }
            catch
            {
                return new LicenseActivationResult { Message = StorageErrorMessage };
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<LicenseStatus> GetStatusCoreAsync()
    {
        string? id = null;
        try
        {
            id = await GetMachineIdAsync().ConfigureAwait(false);
            await OpenDirectoryAsync().ConfigureAwait(false);

            if (ValidKey(await ReadOptionalAsync(_activationFile).ConfigureAwait(false), id))
            {
                return new LicenseStatus { State = LicenseStates.Active, MachineId = id };
            }

            long wallTime = _wallClockMs();
            if (await ReadOptionalAsync(_trialFile).ConfigureAwait(false) is null)
            {
                string trialJson = JsonSerializer.Serialize(
                    new TrialRecord { MachineId = id, StartedAt = wallTime }, JsonOptions);
                await PublishAsync(_trialFile, trialJson).ConfigureAwait(false);
            }

            long startedAt = ParseStartedAt(await ReadOptionalAsync(_trialFile).ConfigureAwait(false), id);
            long day = FloorDiv(wallTime, DayMs);
            long lastDay = await ReadLastSeenDayAsync().ConfigureAwait(false);
            if (wallTime < startedAt - 60_000 || day < lastDay)
            {
                return new LicenseStatus { State = LicenseStates.Clock, MachineId = id };
            }

            long monotonicNow = _monotonicMs();
            _lastSeen = Math.Max(wallTime, _lastSeen + monotonicNow - _monotonicAt);
            _monotonicAt = monotonicNow;

            long today = FloorDiv(_lastSeen, DayMs);
            if (today > lastDay)
            {
                await CreateSeenMarkerAsync(today).ConfigureAwait(false);
            }

            long expiresAt = startedAt + TrialDays * DayMs;
            double remainingDays = Math.Ceiling((expiresAt - _lastSeen) / (double)DayMs);
            long daysLeft = (long)Math.Max(0, remainingDays);
            return new LicenseStatus
            {
                State = daysLeft > 0 ? LicenseStates.Trial : LicenseStates.Expired,
                MachineId = id,
                DaysLeft = daysLeft,
                ExpiresAt = expiresAt,
            };
        }
        catch
        {
            return new LicenseStatus
            {
                State = LicenseStates.Error,
                MachineId = id,
                Message = StorageErrorMessage,
            };
        }
    }

    private async Task OpenDirectoryAsync()
    {
        Directory.CreateDirectory(_directory);
        FileAttributes attributes = File.GetAttributes(_directory);
        if ((attributes & FileAttributes.Directory) == 0 || (attributes & FileAttributes.ReparsePoint) != 0)
        {
            throw new LicenseStorageException();
        }
        await Task.CompletedTask.ConfigureAwait(false);
    }

    private static async Task<string?> ReadOptionalAsync(string file)
    {
        FileAttributes attributes;
        try
        {
            attributes = File.GetAttributes(file);
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }

        if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
        {
            throw new LicenseStorageException();
        }
        if (new FileInfo(file).Length > 1024) throw new LicenseStorageException();

        byte[] bytes;
        try
        {
            bytes = await File.ReadAllBytesAsync(file).ConfigureAwait(false);
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
        if (bytes.Length > 1024) throw new LicenseStorageException();
        return Utf8NoBom.GetString(bytes);
    }

    /// <summary>
    /// Ghi trọn vẹn một tệp mà không ghi đè tệp đã có (giống publish trong licensing.js):
    /// ghi tệp tạm rồi tạo liên kết cứng; nếu đích đã tồn tại thì giữ nguyên.
    /// </summary>
    private async Task PublishAsync(string file, string value)
    {
        string temp = Path.Combine(_directory, Guid.NewGuid().ToString() + ".tmp");
        byte[] bytes = Utf8NoBom.GetBytes(value);
        try
        {
            await using (var stream = new FileStream(
                temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, useAsync: true))
            {
                await stream.WriteAsync(bytes).ConfigureAwait(false);
            }

            if (!CreateHardLink(file, temp, IntPtr.Zero))
            {
                int error = Marshal.GetLastWin32Error();
                if (error != AlreadyExistsError && error != FileExistsError)
                {
                    throw new IOException("Không thể lưu tệp trạng thái bản quyền.", new Win32Exception(error));
                }
            }
        }
        finally
        {
            try { File.Delete(temp); } catch { }
        }
    }

    private async Task<long> ReadLastSeenDayAsync()
    {
        long lastDay = 0;
        foreach (string entry in Directory.EnumerateFileSystemEntries(_directory))
        {
            string? name = Path.GetFileName(entry);
            Match match = SeenPattern.Match(name);
            if (!match.Success) continue;
            if (long.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out long number))
            {
                lastDay = Math.Max(lastDay, number);
            }
        }
        await Task.CompletedTask.ConfigureAwait(false);
        return lastDay;
    }

    private async Task CreateSeenMarkerAsync(long today)
    {
        string path = Path.Combine(_directory, "seen-" + today.ToString(CultureInfo.InvariantCulture));
        try
        {
            await using var stream = new FileStream(
                path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, useAsync: true);
            await stream.WriteAsync(ReadOnlyMemory<byte>.Empty).ConfigureAwait(false);
        }
        catch (IOException) when (File.Exists(path))
        {
            // Một tiến trình khác đã tạo dấu ngày hôm nay.
        }
    }

    private static long ParseStartedAt(string? json, string machineId)
    {
        if (json is null) throw new LicenseStorageException();
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw new LicenseStorageException();
            if (!root.TryGetProperty("machineId", out JsonElement idElement) ||
                idElement.ValueKind != JsonValueKind.String ||
                !string.Equals(idElement.GetString(), machineId, StringComparison.Ordinal))
            {
                throw new LicenseStorageException();
            }
            if (!root.TryGetProperty("startedAt", out JsonElement startedElement) ||
                startedElement.ValueKind != JsonValueKind.Number)
            {
                throw new LicenseStorageException();
            }

            long startedAt;
            if (!startedElement.TryGetInt64(out startedAt))
            {
                if (!startedElement.TryGetDouble(out double number) || !double.IsFinite(number) ||
                    Math.Floor(number) != number || number <= 0 || number > MaxSafeInteger)
                {
                    throw new LicenseStorageException();
                }
                startedAt = (long)number;
            }
            if (startedAt <= 0 || startedAt > MaxSafeInteger) throw new LicenseStorageException();
            return startedAt;
        }
        catch (JsonException)
        {
            throw new LicenseStorageException();
        }
    }

    private static long FloorDiv(long value, long divisor)
    {
        long quotient = value / divisor;
        if ((value % divisor != 0) && ((value < 0) != (divisor < 0))) quotient--;
        return quotient;
    }

    internal static string ComputeMachineId(string machineGuid)
    {
        string guid = machineGuid.Trim().ToLowerInvariant();
        if (!MachineGuidPattern.IsMatch(guid)) throw new InvalidOperationException("Không đọc được mã máy.");

        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes("PMshield:device:v1:" + guid));
        string hex = Convert.ToHexString(hash).ToLowerInvariant()[..32].ToUpperInvariant();
        return string.Join("-", Enumerable.Range(0, 4).Select(index => hex.Substring(index * 8, 8)));
    }

    internal static string ReadMachineGuid()
    {
        using RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using RegistryKey? key = baseKey.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography");
        string? guid = key?.GetValue("MachineGuid") as string;
        if (string.IsNullOrWhiteSpace(guid)) throw new InvalidOperationException("Không đọc được mã máy.");
        return ComputeMachineId(guid);
    }

    private bool ValidKey(string? key, string machineId)
    {
        if (key is null || !KeyPattern.IsMatch(key)) return false;
        string encoded = key[4..];
        if (!TryDecodeBase64Url(encoded, out byte[] signature)) return false;
        byte[] message = Encoding.UTF8.GetBytes("PMshield:v1:" + machineId);
        return Ed25519Verifier.Verify(_publicKey, message, signature);
    }

    private static bool TryDecodeBase64Url(string text, out byte[] bytes)
    {
        bytes = Array.Empty<byte>();
        string padded = text.Replace('-', '+').Replace('_', '/') + "==";
        try
        {
            bytes = Convert.FromBase64String(padded);
        }
        catch (FormatException)
        {
            return false;
        }
        string canonical = Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return string.Equals(canonical, text, StringComparison.Ordinal);
    }

    internal static byte[] ParsePemPublicKey(string pem)
    {
        const string begin = "-----BEGIN PUBLIC KEY-----";
        const string end = "-----END PUBLIC KEY-----";
        int start = pem.IndexOf(begin, StringComparison.Ordinal);
        int finish = pem.IndexOf(end, StringComparison.Ordinal);
        if (start < 0 || finish <= start) throw new InvalidOperationException("Khóa công khai bản quyền không hợp lệ.");
        string base64 = pem[(start + begin.Length)..finish];
        base64 = string.Concat(base64.Where(character => !char.IsWhiteSpace(character)));

        byte[] der;
        try
        {
            der = Convert.FromBase64String(base64);
        }
        catch (FormatException)
        {
            throw new InvalidOperationException("Khóa công khai bản quyền không hợp lệ.");
        }

        ReadOnlySpan<byte> prefix = Convert.FromHexString("302A300506032B6570032100");
        if (der.Length != 44 || !der.AsSpan(0, prefix.Length).SequenceEqual(prefix))
        {
            throw new InvalidOperationException("Khóa công khai bản quyền không hợp lệ.");
        }
        return der[12..44];
    }

    private static byte[] LoadDefaultPublicKey()
    {
#if DEBUG
        // Chỉ có trong bản Debug để bộ kiểm thử dùng cặp khóa thử nghiệm.
        string? overrideFile = Environment.GetEnvironmentVariable("PMSHIELD_LICENSE_PUBLIC_KEY_FILE");
        if (!string.IsNullOrWhiteSpace(overrideFile))
        {
            return ParsePemPublicKey(File.ReadAllText(overrideFile, Encoding.UTF8));
        }
#endif
        using Stream? stream = typeof(LicenseService).Assembly
            .GetManifestResourceStream("PMshield.App.Assets.license-public.pem");
        if (stream is null) throw new InvalidOperationException("Thiếu khóa công khai bản quyền.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return ParsePemPublicKey(reader.ReadToEnd());
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLink(
        string lpFileName,
        string lpExistingFileName,
        IntPtr lpSecurityAttributes);

    private sealed class TrialRecord
    {
        [System.Text.Json.Serialization.JsonPropertyName("machineId")]
        public string MachineId { get; set; } = "";

        [System.Text.Json.Serialization.JsonPropertyName("startedAt")]
        public long StartedAt { get; set; }
    }

    private sealed class LicenseStorageException : Exception
    {
        public LicenseStorageException() : base(StorageErrorMessage) { }
    }
}
