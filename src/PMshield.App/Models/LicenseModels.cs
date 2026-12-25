using System.Text.Json.Serialization;

namespace PMshield.App.Models;

public static class LicenseStates
{
    public const string Active = "active";
    public const string Trial = "trial";
    public const string Expired = "expired";
    public const string Clock = "clock";
    public const string Error = "error";
}

/// <summary>Trạng thái bản quyền, tương ứng với kết quả của licensing.js trong bản Electron.</summary>
public sealed class LicenseStatus
{
    [JsonPropertyName("state")]
    public string State { get; init; } = LicenseStates.Error;

    [JsonPropertyName("machineId")]
    public string? MachineId { get; init; }

    [JsonPropertyName("daysLeft")]
    public long? DaysLeft { get; init; }

    [JsonPropertyName("expiresAt")]
    public long? ExpiresAt { get; init; }

    [JsonPropertyName("message")]
    public string? Message { get; init; }

    [JsonIgnore]
    public bool IsUsable => State is LicenseStates.Trial or LicenseStates.Active;
}

public sealed class LicenseActivationResult
{
    public LicenseStatus? Status { get; init; }
    public string? Message { get; init; }
}
