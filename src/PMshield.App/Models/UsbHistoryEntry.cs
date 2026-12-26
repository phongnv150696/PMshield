using System.ComponentModel;
using System.Text.Json.Serialization;

namespace PMshield.App.Models;

/// <summary>Một thiết bị USB từ lịch sử PnP của Windows.</summary>
public sealed class UsbHistoryEntry : INotifyPropertyChanged
{
    private bool _isSelected;
    private int _number;

    [JsonPropertyName("InstanceID")]
    public string InstanceId { get; set; } = "";

    [JsonPropertyName("DeviceClass")]
    public string? DeviceClass { get; set; }

    [JsonPropertyName("FriendlyName")]
    public string? FriendlyName { get; set; }

    [JsonPropertyName("Type")]
    public string? Type { get; set; }

    [JsonPropertyName("IsStorage")]
    public bool IsStorage { get; set; }

    [JsonPropertyName("IsInfrastructure")]
    public bool IsInfrastructure { get; set; }

    [JsonPropertyName("Present")]
    public bool Present { get; set; }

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

    /// <summary>Số thứ tự hiện tại trong bảng (bắt đầu từ 1).</summary>
    [JsonIgnore]
    public int Number
    {
        get => _number;
        set
        {
            if (_number == value) return;
            _number = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Number)));
        }
    }

    [JsonIgnore] public string DisplayName =>
        string.IsNullOrWhiteSpace(FriendlyName) ? "Thiết bị USB" : FriendlyName;

    [JsonIgnore] public string TypeText => string.IsNullOrWhiteSpace(Type) ? "Chưa xác định" : Type;

    [JsonIgnore] public string LastConnectedText =>
        string.IsNullOrWhiteSpace(LastConnected) ? "Không rõ" : LastConnected;

    [JsonIgnore] public string LastConnectedHint => string.IsNullOrWhiteSpace(LastConnected)
        ? "Windows không ghi nhận thời điểm kết nối."
        : "Giờ địa phương";

    [JsonIgnore] public string ProtectedText => Present ? "Đang kết nối" : "Chỉ xem";

    [JsonIgnore] public string BlockReason
    {
        get
        {
            if (CanDelete) return "";
            if (IsInfrastructure) return "Hub và bộ điều khiển USB chỉ hiển thị để xem.";
            if (DeviceClass == "Monitor") return "Màn hình HDMI đang hoạt động, chỉ xem.";
            if (Present) return "Thiết bị đang kết nối. Hãy ngắt kết nối rồi quét lại.";
            return "Windows chưa xác nhận có thể xóa mục này an toàn.";
        }
    }

    [JsonIgnore] public string SelectionLabel =>
        CanDelete ? "Chọn " + DisplayName + " — " + TypeText : DisplayName + " — không thể xóa";

    [JsonIgnore] public string DeleteActionLabel => "Xóa lịch sử " + DisplayName;
}
