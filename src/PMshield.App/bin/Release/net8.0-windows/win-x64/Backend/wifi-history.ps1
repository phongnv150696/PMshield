$wifiNetworkListRoot = 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\NetworkList'

function New-WifiClient {
    if (-not ('PMshieldWifiClient' -as [type])) {
        Add-Type -Path (Join-Path $PSScriptRoot 'wifi-native.cs') -ErrorAction Stop
    }
    [PMshieldWifiClient]::new()
}

function Get-WifiProfileId($Profile) {
    $scope = 'all'
    if ($Profile.IsPerUser) {
        $scope = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
    }
    "wlan:$($Profile.InterfaceId):${scope}:$($Profile.Name)"
}

function Get-WifiHistoryEntries {
    foreach ($key in Get-ChildItem -LiteralPath (Join-Path $wifiNetworkListRoot 'Profiles') -ErrorAction Stop) {
        $guid = [guid]::Empty
        if (-not [guid]::TryParse($key.PSChildName, [ref]$guid)) { continue }
        $p = Get-ItemProperty -LiteralPath $key.PSPath -ErrorAction Stop
        # NLA records the wireless interface type as 71 (IF_TYPE_IEEE80211).
        if ($p.NameType -ne 71 -or [string]::IsNullOrEmpty($p.ProfileName)) { continue }
        $lastConnected = $null
        if ($p.DateLastConnected -is [byte[]] -and $p.DateLastConnected.Length -eq 16) {
            $date = $p.DateLastConnected
            try {
                $lastConnected = [datetime]::new(
                    [BitConverter]::ToUInt16($date, 0), [BitConverter]::ToUInt16($date, 2),
                    [BitConverter]::ToUInt16($date, 6), [BitConverter]::ToUInt16($date, 8),
                    [BitConverter]::ToUInt16($date, 10), [BitConverter]::ToUInt16($date, 12)
                )
            } catch [ArgumentOutOfRangeException] {}
        }
        [pscustomobject]@{
            Id = "history:$guid"; SSID = [string]$p.ProfileName; LastConnected = $lastConnected;
            Guid = $guid; Path = $key.PSPath; Kind = 'history'; CanDelete = $true
        }
    }
}

function Add-WifiConnectionTimes($Rows) {
    $pending = [System.Collections.Generic.Dictionary[string,object]]::new([StringComparer]::Ordinal)
    foreach ($row in $Rows) {
        if (-not $pending.ContainsKey($row.SSID)) {
            $pending[$row.SSID] = [System.Collections.Generic.List[object]]::new()
        }
        $pending[$row.SSID].Add($row)
    }
    if ($pending.Count -eq 0) { return }

    # Event 8001 is a successful connection. EventData fields are independent of Windows language.
    $filter = @{ LogName = 'Microsoft-Windows-WLAN-AutoConfig/Operational'; Id = 8001 }
    Get-WinEvent -FilterHashtable $filter -ErrorAction SilentlyContinue | ForEach-Object {
        if ($pending.Count -eq 0 -or -not $_.TimeCreated) { return }
        $event = [xml]$_.ToXml()
        $ssidField = $event.Event.EventData.Data | Where-Object Name -CEQ 'SSID' | Select-Object -First 1
        $ssid = [string]$ssidField.'#text'
        if (-not $pending.ContainsKey($ssid)) { return }
        foreach ($row in $pending[$ssid]) {
            if (-not $row.LastConnected -or $_.TimeCreated -gt $row.LastConnected) {
                $row.LastConnected = $_.TimeCreated
            }
        }
        [void]$pending.Remove($ssid)
    }
}

function Get-WifiInventory {
    $rows = [System.Collections.Generic.List[object]]::new()
    $profileError = $null
    $historyUnavailable = $false
    $client = $null
    try {
        $client = New-WifiClient
        foreach ($profile in $client.ListProfiles()) {
            $ssid = $profile.Name
            $auth = $null
            $xml = $client.ReadProfile($profile.InterfaceId, $profile.Name)
            if ($xml) {
                try {
                    $data = ([xml]$xml).WLANProfile
                    $configuredSsid = [string]$data.SSIDConfig.SSID.name
                    if ($configuredSsid.Length) { $ssid = $configuredSsid }
                    $auth = [string]$data.MSM.security.authEncryption.authentication
                } catch {}
            }
            $rows.Add([pscustomobject]@{
                Id = Get-WifiProfileId $profile; SSID = $ssid; Auth = $auth;
                Adapter = $profile.InterfaceDescription; ProfileName = $profile.Name;
                Kind = if ($profile.IsPolicy) { 'policy' } else { 'saved' };
                CanDelete = -not $profile.IsPolicy; LastConnected = $null
            })
        }
    } catch { $profileError = $_.Exception.GetBaseException().Message }
    finally { if ($client) { $client.Dispose() } }

    try {
        foreach ($entry in Get-WifiHistoryEntries) { $rows.Add($entry) }
    } catch { $historyUnavailable = $true }

    Add-WifiConnectionTimes $rows
    foreach ($row in $rows) {
        if ($row.LastConnected) { $row.LastConnected = $row.LastConnected.ToString('dd/MM/yyyy HH:mm:ss') }
    }
    @{ wifi = @($rows.ToArray() | Sort-Object SSID, Kind, Adapter |
        Select-Object Id, SSID, Auth, Adapter, ProfileName, Kind, CanDelete, LastConnected);
        wifiError = $profileError; wifiHistoryUnavailable = $historyUnavailable }
}

function Remove-WifiHistoryEntry($Entry) {
    # Match signature records by GUID, never by network display name.
    $signatureRoot = Join-Path $wifiNetworkListRoot 'Signatures'
    foreach ($category in Get-ChildItem -LiteralPath $signatureRoot -ErrorAction Stop) {
        foreach ($key in Get-ChildItem -LiteralPath $category.PSPath -ErrorAction Stop) {
            $p = Get-ItemProperty -LiteralPath $key.PSPath -ErrorAction Stop
            $guid = [guid]::Empty
            if ([guid]::TryParse($p.ProfileGuid, [ref]$guid) -and $guid -eq $Entry.Guid) {
                Remove-Item -LiteralPath $key.PSPath -Recurse -Force -ErrorAction Stop
            }
        }
    }
    Remove-Item -LiteralPath $Entry.Path -Recurse -Force -ErrorAction Stop
}

function Remove-WifiEntries([string[]]$Ids, [switch]$Scheduled) {
    $removed = [System.Collections.Generic.List[string]]::new()
    $skipped = [System.Collections.Generic.List[object]]::new()
    $profiles = [System.Collections.Generic.Dictionary[string,object]]::new([StringComparer]::Ordinal)
    $history = @{}
    $profileError = $null
    $historyError = $null
    $client = $null
    try {
        if ($Ids -clike 'wlan:*') {
            try {
                $client = New-WifiClient
                foreach ($profile in $client.ListProfiles()) {
                    $profiles[(Get-WifiProfileId $profile)] = $profile
                }
            } catch { $profileError = $_.Exception.GetBaseException().Message }
        }
        if (-not $Scheduled -and $Ids -clike 'history:*') {
            try {
                foreach ($entry in Get-WifiHistoryEntries) { $history[$entry.Id] = $entry }
            } catch { $historyError = $_.Exception.GetBaseException().Message }
        }

        $seen = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
        foreach ($id in $Ids) {
            if (-not $seen.Add($id)) { continue }
            $reason = 'Mục này không còn trong danh sách của Windows. Hãy quét lại.'
            $needsAdmin = $false
            if ($id -clike 'wlan:*') {
                if ($profileError) { $reason = $profileError }
                elseif ($profiles.ContainsKey($id)) {
                    $profile = $profiles[$id]
                    if ($profile.IsPolicy) { $reason = 'Mạng do chính sách Windows quản lý.' }
                    elseif ($Scheduled -and -not $client.IsSafeToForget($profile.InterfaceId, $profile.Name)) {
                        $reason = 'WiFi đang kết nối hoặc không xác định được trạng thái.'
                    }
                    else {
                        $code = $client.DeleteProfile($profile.InterfaceId, $profile.Name)
                        if ($code -eq 0) { $removed.Add($id); continue }
                        $needsAdmin = $code -eq 5
                        $reason = if ($needsAdmin) { 'Windows từ chối quyền xóa cấu hình này.' }
                        else { '{0} (mã {1})' -f [ComponentModel.Win32Exception]::new($code).Message, $code }
                    }
                }
            } elseif (-not $Scheduled -and $id -clike 'history:*') {
                try {
                    if ($historyError) { $reason = $historyError }
                    elseif ($history.ContainsKey($id)) {
                        Remove-WifiHistoryEntry $history[$id]
                        $removed.Add($id)
                        continue
                    }
                } catch { $reason = $_.Exception.GetBaseException().Message }
            }
            $skipped.Add([pscustomobject]@{ Id = $id; Reason = $reason; NeedsAdmin = $needsAdmin })
        }
    } finally { if ($client) { $client.Dispose() } }

    @{ removed = $removed.ToArray(); skipped = $skipped.ToArray() }
}
