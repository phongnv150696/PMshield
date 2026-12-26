param([ValidateSet(1,7,30)][int]$Days = 7)
# Read-only checks adapted from rasoat.bat and evn_set_fw.bat.
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
$since = (Get-Date).AddDays(-$Days)
function Inspect($title, [scriptblock]$read) {
    $items = New-Object 'Collections.Generic.List[string]'
    $state = 'ok'
    $reason = ''
    try { & $read | ForEach-Object { if ($_){ $items.Add([string]$_) } } }
    catch {
        $state = 'unknown'
        $reason = 'Windows chưa cung cấp đủ thông tin. Bạn có thể lưu báo cáo để nhờ hỗ trợ.'
        if ($_.CategoryInfo.Category -in 'PermissionDenied','SecurityError') {
            $reason = 'Windows yêu cầu thêm quyền để đọc mục này.'
        }
        if ($title -eq 'Ứng dụng chạy từ thư mục tạm' -and $_.Exception.Message.StartsWith('Windows không cung cấp vị trí')) {
            $reason = $_.Exception.Message
        }
    }
    [pscustomobject]@{ title=$title; state=$state; reason=$reason; rows=$items.ToArray(); time=(Get-Date).ToString('o') } |
        ConvertTo-Json -Depth 3 -Compress
}
Inspect 'Ai có quyền thay đổi cài đặt máy?' {
    Get-LocalGroupMember -SID 'S-1-5-32-544' | ForEach-Object { $_.Name }
}
Inspect 'Tài khoản trên máy' {
    "Đang sử dụng: $([Security.Principal.WindowsIdentity]::GetCurrent().Name)"
    Get-LocalUser | ForEach-Object { if ($_.Enabled) { "$($_.Name) · Đang bật" } else { "$($_.Name) · Đã tắt" } }
}
function Read-ProcessPath($process) {
    try { $process.Path } catch { }
}
Inspect 'Ứng dụng đang chạy' {
    Get-Process | ForEach-Object {
        [pscustomobject]@{ Name = $_.ProcessName; Path = (Read-ProcessPath $_) }
    } | Group-Object Name, Path | Sort-Object Name | ForEach-Object {
        $process = $_.Group[0]
        "$($process.Name) · $($_.Count) tiến trình · $($process.Path)"
    }
}
Inspect 'Ứng dụng chạy từ thư mục tạm' {
    $roots = @($env:TEMP, "$env:windir\Temp") | ForEach-Object { [IO.Path]::GetFullPath($_).TrimEnd('\') + '\' }
    $unreadable = 0
    foreach ($process in Get-Process) {
        try { $path = $process.Path } catch { $unreadable++; continue }
        if (!$path) { $unreadable++; continue }
        foreach ($root in $roots) {
            if ($path.StartsWith($root, [StringComparison]::OrdinalIgnoreCase)) {
                "$($process.ProcessName) · $path · PID $($process.Id)"
                break
            }
        }
    }
    if ($unreadable) { throw "Windows không cung cấp vị trí tệp của $unreadable tiến trình. Các mục đọc được vẫn xuất hiện trong bảng." }
}
Inspect 'Cảnh báo do Microsoft Defender ghi nhận' {
    $filter = @{LogName='Microsoft-Windows-Windows Defender/Operational'; Id=1116; StartTime=$since}
    try {
        Get-WinEvent -FilterHashtable $filter | ForEach-Object {
            $fields = @{}
            foreach ($field in ([xml]$_.ToXml()).Event.EventData.Data) { $fields[$field.GetAttribute('Name')] = $field.InnerText }
            $name = $fields['Threat Name']
            if (!$name) { $name = 'Phát hiện được Defender ghi lại' }
            "$name · $($_.TimeCreated.ToString('dd/MM/yyyy HH:mm')) · $($fields['Path'])"
        }
    } catch { if ($_.FullyQualifiedErrorId -notlike 'NoMatchingEventsFound*') { throw } }
}
Inspect 'Ứng dụng đang dùng mạng' {
    $processes = @{}
    Get-Process | ForEach-Object {
        $processes[[int]$_.Id] = [pscustomobject]@{ Name = $_.ProcessName; Path = (Read-ProcessPath $_) }
    }
    try { $connections = @(Get-NetTCPConnection) }
    catch {
        $lines = & "$env:windir\System32\netstat.exe" -ano -p tcp
        if ($LASTEXITCODE -ne 0) { throw 'netstat unavailable' }
        foreach ($line in $lines) {
            if ($line -notmatch '^\s*TCP\s+(\S+)\s+(\S+)\s+(\S+)\s+(\d+)\s*$') { continue }
            $local, $remote, $state, $owner = $Matches[1], $Matches[2], $Matches[3], $Matches[4]
            $process = $processes[[int]$owner]
            $name = $process.Name
            if (!$name) { $name = 'Windows chưa xác định được tên' }
            $label = switch ($state) { 'ESTABLISHED' { 'Đang kết nối' } 'LISTENING' { 'Đang chờ kết nối' } default { $state } }
            "$name · $label · $local → $remote · PID $owner · $($process.Path)"
        }
        return
    }
    $connections | Where-Object State -in 'Established','Listen' | ForEach-Object {
        $process = $processes[[int]$_.OwningProcess]
        $name = $process.Name
        if (!$name) { $name = 'Windows chưa xác định được tên' }
        if ($_.State -eq 'Listen') { "$name · Đang chờ kết nối · $($_.LocalAddress):$($_.LocalPort) · PID $($_.OwningProcess) · $($process.Path)" }
        else { "$name · Đang kết nối · $($_.LocalAddress):$($_.LocalPort) → $($_.RemoteAddress):$($_.RemotePort) · PID $($_.OwningProcess) · $($process.Path)" }
    }
}
Inspect 'Tường lửa của mạng đang dùng' {
    $firewall = New-Object -ComObject HNetCfg.FwPolicy2
    $active = $firewall.CurrentProfileTypes
    if (!$active) { 'Chưa có mạng đang dùng.' }
    foreach ($profile in @(1,2,4)) {
        if (!($profile -band $active)) { continue }
        $label = switch ($profile) { 1 {'Mạng cơ quan'} 2 {'Mạng riêng'} 4 {'Mạng công cộng'} }
        if ($firewall.FirewallEnabled($profile)) { "$label · Tường lửa đang bật" }
        else { "Cần xem lại · Tường lửa đang tắt ($label). Hãy hỏi người quản lý máy." }
    }
}
Inspect 'Điều khiển máy từ xa' {
    $path = 'HKLM:\SYSTEM\CurrentControlSet\Control\Terminal Server'
    $policy = (Get-ItemProperty 'HKLM:\SOFTWARE\Policies\Microsoft\Windows NT\Terminal Services' -ErrorAction SilentlyContinue).fDenyTSConnections
    if ($null -eq $policy) { $policy = Get-ItemPropertyValue $path fDenyTSConnections }
    if ($policy -eq 0) { 'Windows cho phép dùng Bàn làm việc từ xa. Nếu bạn không dùng tính năng này, hãy hỏi người quản lý máy.' }
    else { 'Windows đã tắt Bàn làm việc từ xa.' }
}
Inspect 'Chương trình mở khi đăng nhập' {
    foreach ($base in 'HKCU:\Software','HKLM:\Software','HKLM:\Software\WOW6432Node') {
        foreach ($suffix in 'Run','RunOnce') {
            $path = "$base\Microsoft\Windows\CurrentVersion\$suffix"
            if (Test-Path $path) {
                $key = Get-Item $path
                foreach ($name in $key.GetValueNames()) { "$name · $($key.GetValue($name))" }
            }
        }
    }
    foreach ($location in 'Startup','CommonStartup') {
        $path = [Environment]::GetFolderPath($location)
        if ($path -and (Test-Path $path)) { Get-ChildItem -File -LiteralPath $path | ForEach-Object { $_.FullName } }
    }
}
Inspect 'Công việc Windows đã hẹn giờ' {
    Get-ScheduledTask | Where-Object State -ne 'Disabled' | ForEach-Object {
        $info = $_ | Get-ScheduledTaskInfo
        $next = if ($info.NextRunTime -and $info.NextRunTime.Year -gt 2000) { $info.NextRunTime.ToString('dd/MM/yyyy HH:mm') } else { 'Theo điều kiện đã đặt' }
        "$($_.TaskPath)$($_.TaskName) · $next"
    }
}
Inspect 'Cài đặt bảo vệ thông tin đăng nhập' {
    $key = Get-Item 'HKLM:\SYSTEM\CurrentControlSet\Control\SecurityProviders\WDigest'
    switch ($key.GetValue('UseLogonCredential')) {
        1 { 'Cần xem lại · Máy cho phép lưu thông tin đăng nhập theo cách cũ. Hãy nhờ người quản lý kiểm tra.' }
        0 { 'Máy đã tắt tùy chọn lưu thông tin đăng nhập theo cách cũ.' }
        default { 'Windows đang dùng cài đặt mặc định hoặc chưa xác định.' }
    }
}
Inspect 'Tệp Windows dùng ở màn hình đăng nhập' {
    foreach ($file in 'atbroker','magnify','narrator','osk','sethc','utilman','displayswitch') {
        $path = Join-Path $env:windir "System32\$file.exe"
        if (!(Test-Path -LiteralPath $path)) { "$file.exe · Không có trên máy"; continue }
        $sig = Get-AuthenticodeSignature -LiteralPath $path
        if ($sig.Status -eq 'Valid') { "$file.exe · Đã xác minh chữ ký · $($sig.SignerCertificate.Subject)" }
        else { "Cần xem lại · $file.exe · Windows chưa xác minh được chữ ký ($($sig.Status)). Hãy nhờ người hỗ trợ đối chiếu." }
    }
}
Inspect 'Cài đặt chuyển tiếp kết nối' {
    $base = 'HKLM:\SYSTEM\CurrentControlSet\Services\PortProxy'
    if (Test-Path $base) {
        Get-ChildItem $base -Recurse | ForEach-Object {
            foreach ($name in $_.GetValueNames()) { "$name → $($_.GetValue($name))" }
        }
    }
}
Inspect 'Chương trình chạy khi có sự kiện' {
    Get-CimInstance -Namespace root/subscription -ClassName __FilterToConsumerBinding | ForEach-Object { "$($_.Filter) → $($_.Consumer)" }
}
Inspect 'Cài đặt tương thích ứng dụng' {
    $base = 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\AppCompatFlags'
    foreach ($sub in 'InstalledSDB','Custom') {
        if (Test-Path "$base\$sub") { Get-ChildItem "$base\$sub" | ForEach-Object { $_.PSChildName } }
    }
}
Inspect 'Dấu vết công cụ quản trị từ xa' {
    $path = Join-Path $env:windir 'PSEXESVC.exe'
    if (Test-Path $path) { "Có tệp $path. Người hỗ trợ có thể đã dùng công cụ này để quản trị máy." }
}
foreach ($source in @(
    @{title='Phiên đăng nhập từ xa'; log='Microsoft-Windows-TerminalServices-LocalSessionManager/Operational'; ids=@(21,25)},
    @{title='Cài đặt Windows'; log='Setup'},
    @{title='Lỗi ứng dụng'; log='Application'; level=2},
    @{title='Lỗi hệ thống'; log='System'; level=2}
)) {
    Inspect "$($source.title) · $Days ngày qua (tối đa 100 mục)" {
        $query = @{LogName=$source.log;StartTime=$since}
        if ($source.ids) { $query.Id=$source.ids }
        if ($source.level) { $query.Level=$source.level }
        try {
            Get-WinEvent -FilterHashtable $query -MaxEvents 100 | ForEach-Object {
                if ($source.ids) {
                    $address = ([xml]$_.ToXml()).Event.UserData.EventXML.Address
                    if (!$address -or $address -in 'LOCAL','-','127.0.0.1','::1') { return }
                    "$($_.TimeCreated.ToString('dd/MM HH:mm')) · Kết nối từ $address"
                } else { "$($_.TimeCreated.ToString('dd/MM HH:mm')) · $($_.ProviderName) · $($_.Message)" }
            }
        } catch { if ($_.FullyQualifiedErrorId -notlike 'NoMatchingEventsFound*') { throw } }
    }
}
foreach ($dir in @($env:windir,"$env:windir\System32",$env:TEMP,$env:PUBLIC,$env:ProgramData,$env:APPDATA,$env:LOCALAPPDATA)) {
    Inspect "Tệp vừa thay đổi · $dir (tối đa 100 tệp)" {
        Get-ChildItem -File -Force -LiteralPath $dir | Where-Object { $_.LastWriteTime -ge $since -or $_.CreationTime -ge $since } |
            Sort-Object LastWriteTime -Descending | Select-Object -First 100 | ForEach-Object {
                "$($_.Name) · Tạo $($_.CreationTime.ToString('dd/MM/yyyy HH:mm')) · Sửa $($_.LastWriteTime.ToString('dd/MM/yyyy HH:mm'))"
            }
    }
}
Inspect 'Bản cập nhật Windows đã ghi nhận' {
    Get-HotFix | Sort-Object InstalledOn -Descending | ForEach-Object { "$($_.HotFixID) · $($_.Description) · $($_.InstalledOn)" }
}
