# Identify USB devices by Windows PnP class and transport, not by display name.
function Get-USBHistory([switch]$SkipLastConnected) {
    $pnpDevices = @(Get-PnpDevice -ErrorAction Stop)
    $usbDevices = @($pnpDevices | Where-Object InstanceId -Match '^USB\\VID_[0-9A-F]{4}&PID_[0-9A-F]{4}')
    $diskDevices = @($pnpDevices | Where-Object {
        $_.Class -eq 'DiskDrive' -and $_.InstanceId -match '^(USBSTOR|SCSI)\\DISK'
    })
    $peripheralChildren = @($pnpDevices | Where-Object {
        ($_.Class -in 'Mouse', 'Keyboard' -and $_.InstanceId -match '^HID\\VID_') -or
            $_.InstanceId -like 'USBPRINT\*'
    })

    $enumRoot = 'HKLM:\SYSTEM\CurrentControlSet\Enum'
    $usbProperties = @{}
    $uasContainers = @{}
    foreach ($device in $usbDevices) {
        $props = Get-ItemProperty -LiteralPath (Join-Path $enumRoot $device.InstanceId) -ErrorAction SilentlyContinue
        $usbProperties[$device.InstanceId] = $props
        $container = [guid]::Empty
        if ($props.Service -eq 'UASPStor' -and [guid]::TryParse($props.ContainerID, [ref]$container) -and
            $container -ne [guid]::Empty -and $container -ne [guid]'00000000-0000-0000-ffff-ffffffffffff') {
            $uasContainers[$container] = $true
        }
    }

    $rows = [System.Collections.Generic.List[object]]::new()
    $peripheralClasses = @{}
    if ($peripheralChildren.Count -gt 0) {
        $childClasses = @{}
        foreach ($device in $peripheralChildren) {
            $childClasses[$device.InstanceID] = if ($device.InstanceID -like 'USBPRINT\*') { 'Printer' } else { $device.Class }
        }
        foreach ($link in Get-PnpDeviceProperty -InstanceId $peripheralChildren.InstanceId -KeyName 'DEVPKEY_Device_Parent' -ErrorAction SilentlyContinue) {
            if (-not $usbProperties.ContainsKey([string]$link.Data)) { continue }
            $class = $childClasses[$link.InstanceId]
            if (-not $class) { continue }
            if (-not $peripheralClasses.ContainsKey($link.Data)) { $peripheralClasses[$link.Data] = @{} }
            $peripheralClasses[$link.Data][$class] = $true
        }
    }

    foreach ($device in $diskDevices) {
        $id = $device.InstanceId
        if ($id.StartsWith('SCSI\', [StringComparison]::OrdinalIgnoreCase)) {
            # A disconnected UASP disk can lose its PnP parent. Its persistent
            # container ID still ties it to the USB storage controller.
            $props = Get-ItemProperty -LiteralPath (Join-Path $enumRoot $id) -ErrorAction SilentlyContinue
            $container = [guid]::Empty
            $parent = $null
            $parentProperty = Get-PnpDeviceProperty -InstanceId $id -KeyName 'DEVPKEY_Device_Parent' -ErrorAction SilentlyContinue
            if ($parentProperty) { $parent = [string]$parentProperty.Data }
            $hasContainerLink = [guid]::TryParse($props.ContainerID, [ref]$container) -and
                $container -ne [guid]::Empty -and
                $container -ne [guid]'00000000-0000-0000-ffff-ffffffffffff' -and
                $uasContainers.ContainsKey($container)
            # SCSI disks whose parent is PCI are internal disks.
            if (-not $hasContainerLink -and $parent -notlike 'USB\*') { continue }
        }
        $name = $device.FriendlyName
        if (-not $name) { $name = 'Ổ lưu trữ USB' }
        $identity = $id.Split('\')[1].Replace('_', ' ') + ' ' + $name
        $type = 'Ổ cứng'
        $isStorage = $true
        if ($identity -match 'CARD.?READER|MEMORY.?CARD|SD/MMC|MULTI.?CARD|USB.?READER') {
            $type = 'Đọc thẻ'
            $isStorage = $false
        }

        $rows.Add((New-USBHistoryRow $device $name $type $isStorage))
    }

    foreach ($device in $usbDevices) {
        $id = $device.InstanceId
        $props = $usbProperties[$id]
        $service = $props.Service
        $classes = $peripheralClasses[$id]
        $isMouse = $device.Class -eq 'Mouse' -or $classes.Mouse
        $isKeyboard = $device.Class -eq 'Keyboard' -or $classes.Keyboard
        $isPrinter = $device.Class -in 'Printer', 'PrintQueue', 'USBPrint' -or $classes.Printer -or
            $service -in 'USBPRINT', 'DOT4USB' -or $props.CompatibleIDs -match '^USB\\CLASS_07(?:&|$)'
        $isHub = $service -in 'USBHUB', 'USBHUB3' -or $props.CompatibleIDs -match '^USB\\CLASS_09(?:&|$)'
        # CCID smart-card readers (class 0B) are distinct from USB mass storage (class 08).
        $isSmartCardReader = $device.Class -eq 'SmartCardReader' -or $props.CompatibleIDs -match '^USB\\CLASS_0B(?:&|$)'
        $nameForClassification = (($device.FriendlyName, $props.DeviceDesc, $props.CompatibleIDs) -join ' ')
        $isPhone = $device.Class -eq 'WPD' -or $service -eq 'WUDFWpdMtp' -or
            $nameForClassification -match '(?i)Android|MTP|Portable Device|Phone|Smartphone|Galaxy|Pixel'
        $isMassStorage = -not ($isSmartCardReader -or $isPhone) -and
            ($service -in 'USBSTOR', 'UASPStor' -or $props.CompatibleIDs -match '^USB\\CLASS_08(?:&|$)')
        $isController = $service -in 'USBXHCI', 'USBEHCI', 'USBOHCI', 'USBUHCI'
        $type = if ($isHub) { 'Hub USB' }
        elseif ($isSmartCardReader) { 'Đầu đọc thẻ thông minh' }
        elseif ($isPhone) { 'Dien thoai / Android (MTP)' }
        elseif ($isMassStorage) { 'Lưu trữ USB' }
        elseif ($isController) { 'Điều khiển USB' }
        elseif ($isPrinter) { 'Máy in' }
        elseif ($isMouse -and $isKeyboard) { 'Chuột/bàn phím' }
        elseif ($isMouse) { 'Chuột' }
        elseif ($isKeyboard) { 'Bàn phím' }
        elseif ($service -eq 'USBCCGP') { 'USB đa năng' }
        elseif ($device.Class -eq 'HIDClass' -or $service -eq 'HidUsb') { 'USB nhập liệu' }
        else { 'USB khác' }
        $name = $device.FriendlyName
        if (-not $name) { $name = $props.DeviceDesc -replace '^.*%;', '' }
        if (-not $name) { $name = 'Thiết bị USB' }
        $rows.Add((New-USBHistoryRow $device $name $type $isMassStorage ($isHub -or $isController)))
    }

    if (-not $SkipLastConnected -and $rows.Count -gt 0) {
        $lastArrivals = @{}
        foreach ($prop in Get-PnpDeviceProperty -InstanceId @($rows.InstanceID) -KeyName 'DEVPKEY_Device_LastArrivalDate' -ErrorAction SilentlyContinue) {
            if ($prop.Data -is [datetime]) {
                $arrival = $prop.Data
                if ($arrival.Kind -eq [DateTimeKind]::Local) { $arrival = $arrival.ToUniversalTime() }
                $lastArrivals[$prop.InstanceId] = $arrival
            }
        }
        foreach ($row in $rows) { $row.LastConnected = $lastArrivals[$row.InstanceID] }
    }

    # Sort by the arrival instant before formatting it in local time for display.
    $rows | Sort-Object @{ Expression = 'LastConnected'; Descending = $true },
        @{ Expression = 'IsStorage'; Descending = $true }, FriendlyName, InstanceID | ForEach-Object {
            if ($null -ne $_.LastConnected) {
                $_.LastConnected = $_.LastConnected.ToLocalTime().ToString('yyyy-MM-dd HH:mm:ss')
            }
            $_
        }
}

function New-USBHistoryRow($Device, [string]$Name, [string]$Type, [bool]$IsStorage, [bool]$IsInfrastructure = $false) {
    $validId = $Device.InstanceID -match '^(?:(?:USBSTOR|SCSI)\\DISK[A-Z0-9_&.+-]*|USB\\VID_[A-F0-9]{4}&PID_[A-F0-9]{4}[A-Z0-9_&.+-]*)\\[A-Z0-9_&.+-]+$'
    [pscustomobject]@{
        InstanceID = $Device.InstanceId
        DeviceClass = $Device.Class
        FriendlyName = $Name
        Type = $Type
        IsStorage = $IsStorage
        IsInfrastructure = $IsInfrastructure
        Present = $Device.Present
        CanDelete = $validId -and -not $IsInfrastructure -and $Device.Present -eq $false
        LastConnected = $null
    }
}

function Remove-USBHistoryEntries([string[]]$InstanceIds) {
    $eligible = @{}
    foreach ($device in Get-USBHistory -SkipLastConnected) {
        if ($device.CanDelete) { $eligible[$device.InstanceID] = $device }
    }

    $removed = [System.Collections.Generic.List[string]]::new()
    $skipped = [System.Collections.Generic.List[object]]::new()
    foreach ($id in ($InstanceIds | Select-Object -Unique)) {
        $reason = 'Mục không còn trong danh sách, đang kết nối hoặc được Windows bảo vệ.'
        if ($id -and $eligible.ContainsKey($id)) {
            $device = $eligible[$id]
            # Recheck the exact device just before removal, in case it was reconnected.
            $current = Get-PnpDevice -InstanceId $device.InstanceID -ErrorAction SilentlyContinue
            if ($current.InstanceId -eq $device.InstanceID -and $current.Class -eq $device.DeviceClass -and $current.Present -eq $false) {
                try {
                    $process = Start-Process -FilePath "$env:SystemRoot\System32\pnputil.exe" `
                        -ArgumentList @('/remove-device', $device.InstanceID) -WindowStyle Hidden -Wait -PassThru -ErrorAction Stop
                    if ($process.ExitCode -eq 0) {
                        $removed.Add($device.InstanceID)
                        continue
                    }
                    $reason = "Windows không xác nhận đã xóa mục (mã $($process.ExitCode))."
                } catch {
                    $reason = 'Không thể chạy công cụ quản lý thiết bị Windows: ' + $_.Exception.Message
                }
            }
        }
        $skipped.Add([pscustomobject]@{ InstanceID = $id; Reason = $reason })
    }
    return @{ removed = $removed.ToArray(); skipped = $skipped.ToArray() }
}
