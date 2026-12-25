using System.ComponentModel;
using System.Text.Json.Serialization;

namespace PMshield.App.Models;

/// <summary>Một mục WiFi: hồ sơ đã lưu (wlan:) hoặc bản ghi lịch sử (history:).</summary>
public sealed class WifiHistoryEntry : INotifyPropertyChanged
{
    private bool _isSelected;

    [JsonPropertyName("Id")]
    public string Id { get; set; } = "";

    [JsonPropertyName("SSID")]
    public string Ssid { get; set; } = "";

    [JsonPropertyName("Auth")]
    public string? Auth { get; set; }

    [JsonPropertyName("Adapter")]
    public string? Adapter { get; set; }

    [JsonPropertyName("ProfileName")]
    public string? ProfileName { get; set; }

    [JsonPropertyName("Kind")]
    public string Kind { get; set; } = "";

    [JsonPropertyName("CanDelete")]
    public bool CanDelete { get; set; }

    [JsonPropertyName("LastConnected")]
    public string? LastConnected { get; set; }

    [JsonIgnore]
    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (value && !CanDelete) return;
            if (_isSelected == value) return;
            _isSelected = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
            SelectionChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public event EventHandler? SelectionChanged;

    [JsonIgnore] public string StatusText => Kind switch
    {
        "saved" => "Đã lưu",
        "history" => "Chỉ lịch sử",
        "policy" => "Chính sách",
        _ => "Không rõ",
    };

    [JsonIgnore] public string AuthText => string.IsNullOrWhiteSpace(Auth) ? "Không rõ" : Auth;

    [JsonIgnore] public string LastConnectedText =>
        string.IsNullOrWhiteSpace(LastConnected) ? "Không rõ" : LastConnected;

    [JsonIgnore] public string LastConnectedHint => string.IsNullOrWhiteSpace(LastConnected)
        ? "Windows không còn ghi nhận lần kết nối thành công."
        : "Giờ địa phương";

    [JsonIgnore] public string Description
    {
        get
        {
            string name = !string.IsNullOrWhiteSpace(ProfileName) &&
                          !string.Equals(ProfileName, Ssid, StringComparison.Ordinal)
                ? $"{Ssid} ({ProfileName})"
                : Ssid;
            var parts = new List<string> { name, StatusText };
            if (!string.IsNullOrWhiteSpace(Adapter)) parts.Add(Adapter);
            return string.Join(" · ", parts);
        }
    }

    [JsonIgnore] public string SelectionLabel =>
        CanDelete ? "Chọn " + Ssid : Ssid + " — không thể xóa";

    [JsonIgnore] public string BlockReason => CanDelete
        ? ""
        : Kind == "policy"
            ? "Mạng do chính sách Windows quản lý."
            : "Windows chưa xác nhận có thể xóa mục này an toàn.";

    [JsonIgnore] public string DeleteActionLabel => "Xóa " + Description;
}
