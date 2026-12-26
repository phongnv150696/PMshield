# Inventory the external data ports, not every component on the internal USB bus.
function Get-USBHistory([switch]$SkipLastConnected) {
    $pnpDevices = @(Get-PnpDevice -ErrorAction Stop)
    $usbDevices = @($pnpDevices | Where-Object InstanceId -Match '^USB\\VID_[0-9A-F]{4}&PID_[0-9A-F]{4}')
    $diskDevices = @($pnpDevices | Where-Object Class -eq 'DiskDrive')
    $peripheralChildren = @($pnpDevices | Where-Object {
        ($_.Class -in 'Mouse', 'Keyboard' -and $_.InstanceId -match '^HID\\VID_') -or
            $_.InstanceId -like 'USBPRINT\*'
    })

    $enumRoot = 'HKLM:\SYSTEM\CurrentControlSet\Enum'
    $localContainer = [guid]'00000000-0000-0000-ffff-ffffffffffff'
    $deviceInfo = @{}
    $inventoryIds = @($usbDevices.InstanceId + $diskDevices.InstanceId | Where-Object { $_ })
    if ($inventoryIds.Count -gt 0) {
        $keys = @('Parent', 'ContainerId', 'InLocalMachineContainer', 'Capabilities',
            'RemovalPolicy', 'BusReportedDeviceDesc') | ForEach-Object { "DEVPKEY_Device_$_" }
        foreach ($property in Get-PnpDeviceProperty -InstanceId $inventoryIds -KeyName $keys -ErrorAction SilentlyContinue) {
            if (-not $deviceInfo.ContainsKey($property.InstanceId)) { $deviceInfo[$property.InstanceId] = @{} }
            $deviceInfo[$property.InstanceId][$property.KeyName.Substring('DEVPKEY_Device_'.Length)] = $property.Data
        }
    }

    $usbProperties = @{}
    $containers = @{}
    $externalUsb = @{}
    $externalContainers = @{}
    foreach ($device in $usbDevices) {
        $id = $device.InstanceId
        $props = Get-ItemProperty -LiteralPath (Join-Path $enumRoot $id) -ErrorAction SilentlyContinue
        $usbProperties[$id] = $props
        $info = $deviceInfo[$id]
        $container = [guid]::Empty
        $containerValue = if ($info.ContainerId) { $info.ContainerId } else { $props.ContainerID }
        [void][guid]::TryParse([string]$containerValue, [ref]$container)
        $containers[$id] = $container

        # A USB interface inherits the physical device's evidence below.
        if ($id -match '^USB\\[^\\]+&MI_[0-9A-F]{2}\\' -or
            $info.InLocalMachineContainer -eq $true -or $container -eq $localContainer) { continue }

        $capabilities = if ($null -ne $info.Capabilities) { $info.Capabilities } else { $props.Capabilities }
        # CM_DEVCAP_REMOVABLE or an explicit Windows removal policy.
        if (($capabilities -band 4) -or $info.RemovalPolicy -in 2, 3) {
            $externalUsb[$id] = $true
            if ($container -ne [guid]::Empty) { $externalContainers[$container] = $true }
        }
    }
    foreach ($device in $usbDevices) {
        $id = $device.InstanceId
        $info = $deviceInfo[$id]
        $container = $containers[$id]
        if ($info.InLocalMachineContainer -eq $true -or $container -eq $localContainer) { continue }
        if ($externalUsb.ContainsKey([string]$info.Parent) -or $externalContainers.ContainsKey($container)) {
            $externalUsb[$id] = $true
        }
    }

    $uasContainers = @{}
    foreach ($id in $externalUsb.Keys) {
        $container = $containers[$id]
        if ($usbProperties[$id].Service -eq 'UASPStor' -and $container -ne [guid]::Empty) {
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
            if (-not $externalUsb.ContainsKey([string]$link.Data)) { continue }
            $class = $childClasses[$link.InstanceId]
            if (-not $class) { continue }
            if (-not $peripheralClasses.ContainsKey($link.Data)) { $peripheralClasses[$link.Data] = @{} }
            $peripheralClasses[$link.Data][$class] = $true
        }
    }

    $sdDisks = @{}
    $mmcDisks = @{}
    if (-not $SkipLastConnected) {
        # The storage bus is useful when a PCIe SD reader exposes the card as SCSI.
        foreach ($disk in Get-Disk -ErrorAction SilentlyContinue) {
            if ($disk.BusType -notin 'SD', 'MMC' -or $disk.Path -notmatch '^\\\\\?\\([^#]+)#([^#]+)#([^#]+)#') { continue }
            $id = '{0}\{1}\{2}' -f $Matches[1], $Matches[2], $Matches[3]
            if ($disk.BusType -eq 'SD') { $sdDisks[$id] = $true }
            else { $mmcDisks[$id] = $true }
        }

        foreach ($reader in $pnpDevices | Where-Object {
            $_.Class -in 'SDHost', 'MTD' -and $_.FriendlyName -match '(?i)\b(?:Card\s*Reader|SD/MMC|SD\s+Host)\b'
        }) {
            $rows.Add((New-USBHistoryRow $reader $reader.FriendlyName 'Đầu đọc SD/microSD' $false))
        }
    }

    foreach ($device in $diskDevices) {
        $id = $device.InstanceId
        $info = $deviceInfo[$id]
        $name = $device.FriendlyName
        $identity = ($id + ' ' + $name).Replace('_', ' ')
        if (-not $SkipLastConnected -and -not $mmcDisks.ContainsKey($id) -and
            ($sdDisks.ContainsKey($id) -or
            ($id -match '^(?:SD|SDSTOR)\\' -and $identity -notmatch '\b(?:EMMC|MMC)\b'))) {
            if (-not $name) { $name = 'Thẻ nhớ' }
            $rows.Add((New-USBHistoryRow $device $name 'Thẻ SD/microSD' $true -ReadOnly))
            continue
        }
        if ($id -notmatch '^(USBSTOR|SCSI)\\DISK' -or $info.InLocalMachineContainer -eq $true) { continue }

        $props = Get-ItemProperty -LiteralPath (Join-Path $enumRoot $id) -ErrorAction SilentlyContinue
        $container = [guid]::Empty
        $containerValue = if ($info.ContainerId) { $info.ContainerId } else { $props.ContainerID }
        [void][guid]::TryParse([string]$containerValue, [ref]$container)
        $parent = [string]$info.Parent
        # Disconnected disks can lose their parents. A matching external container
        # can still tie a USBSTOR disk or a UASP disk to its physical USB device.
        if ($container -eq $localContainer -or $parent -like 'PCI\*') { continue }
        $externalParent = $externalUsb.ContainsKey($parent)
        if ($id -like 'SCSI\*') {
            if (-not (($externalParent -and $usbProperties[$parent].Service -eq 'UASPStor') -or
                $uasContainers.ContainsKey($container))) { continue }
        }
        elseif (-not ($externalParent -or $externalContainers.ContainsKey($container))) { continue }

        if (-not $name) { $name = 'Thiết bị lưu trữ USB' }
        $type = 'Lưu trữ USB'
        $isStorage = $true
        if ($identity -match 'CARD.?READER|MEMORY.?CARD|SD/MMC|MULTI.?CARD|USB.?READER') {
            $type = 'Đầu đọc thẻ USB'
            $isStorage = $false
        }
        elseif ($identity -match '\b(?:MICRO[\s-]?SD|SDHC|SDXC)\b') {
            $type = 'Thẻ SD/microSD'
        }
        $rows.Add((New-USBHistoryRow $device $name $type $isStorage))
    }

    foreach ($device in $usbDevices) {
        $id = $device.InstanceId
        if (-not $externalUsb.ContainsKey($id)) { continue }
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
        $nameForClassification = (($device.FriendlyName, $deviceInfo[$id].BusReportedDeviceDesc, $props.DeviceDesc, $props.CompatibleIDs) -join ' ')
        $isPhone = $device.Class -eq 'WPD' -or $service -eq 'WUDFWpdMtp' -or
            $nameForClassification -match '(?i)Android|MTP|Portable Device|Phone|Smartphone|Galaxy|Pixel'
        $isMassStorage = -not ($isSmartCardReader -or $isPhone) -and
            ($service -in 'USBSTOR', 'UASPStor' -or $props.CompatibleIDs -match '^USB\\CLASS_08(?:&|$)')
        $isController = $service -in 'USBXHCI', 'USBEHCI', 'USBOHCI', 'USBUHCI'
        if ($isController) { continue }
        $isCardReader = $isMassStorage -and $nameForClassification -match 'Card\s*Reader|SD/MMC|Multi.?Card'
        $type = if ($isHub) { 'Hub USB' }
        elseif ($isSmartCardReader) { 'Đầu đọc thẻ thông minh' }
        elseif ($isPhone) { 'Điện thoại / MTP' }
        elseif ($isCardReader) { 'Đầu đọc thẻ USB' }
        elseif ($isMassStorage) { 'Lưu trữ USB' }
        elseif ($isPrinter) { 'Máy in' }
        elseif ($isMouse -and $isKeyboard) { 'Chuột/bàn phím' }
        elseif ($isMouse) { 'Chuột' }
        elseif ($isKeyboard) { 'Bàn phím' }
        elseif ($service -eq 'USBCCGP') { 'USB đa năng' }
        elseif ($device.Class -eq 'HIDClass' -or $service -eq 'HidUsb') { 'USB nhập liệu' }
        else { 'USB khác' }
        $name = $device.FriendlyName
        if (-not $name -or $service -eq 'USBCCGP') {
            if ($deviceInfo[$id].BusReportedDeviceDesc) { $name = $deviceInfo[$id].BusReportedDeviceDesc }
        }
        if (-not $name) { $name = $props.DeviceDesc -replace '^.*%;', '' }
        if (-not $name) { $name = 'Thiết bị USB' }
        $rows.Add((New-USBHistoryRow $device $name $type ($isMassStorage -and -not $isCardReader) $isHub))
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

    if (-not $SkipLastConnected) {
        foreach ($display in Get-ActiveHdmiDisplays) { $rows.Add($display) }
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

function Get-ActiveHdmiDisplays {
    # WMI reports the active signal type, not a plug-in history.
    $outputs = @(Get-CimInstance -Namespace root/wmi -ClassName WmiMonitorConnectionParams -ErrorAction SilentlyContinue |
        Where-Object { $_.Active -and $_.VideoOutputTechnology -eq 5 })
    if ($outputs.Count -eq 0) { return }

    $names = @{}
    foreach ($monitor in Get-CimInstance -Namespace root/wmi -ClassName WmiMonitorID -ErrorAction SilentlyContinue) {
        $names[$monitor.InstanceName] = -join ($monitor.UserFriendlyName | Where-Object { $_ } | ForEach-Object { [char]$_ })
    }
    foreach ($output in $outputs) {
        $name = $names[$output.InstanceName]
        if (-not $name) { $name = 'Màn hình ngoài' }
        $device = [pscustomobject]@{ InstanceID = ($output.InstanceName -replace '_\d+$'); Class = 'Monitor'; Present = $true }
        New-USBHistoryRow $device $name 'Màn hình HDMI' $false
    }
}

function New-USBHistoryRow($Device, [string]$Name, [string]$Type, [bool]$IsStorage, [bool]$IsInfrastructure = $false, [switch]$ReadOnly) {
    $validId = $Device.InstanceID -match '^(?:(?:USBSTOR|SCSI)\\DISK[A-Z0-9_&.+-]*|USB\\VID_[A-F0-9]{4}&PID_[A-F0-9]{4}[A-Z0-9_&.+-]*)\\[A-Z0-9_&.+-]+$'
    [pscustomobject]@{
        InstanceID = $Device.InstanceId
        DeviceClass = $Device.Class
        FriendlyName = $Name
        Type = $Type
        IsStorage = $IsStorage
        IsInfrastructure = $IsInfrastructure
        Present = $Device.Present
        CanDelete = $validId -and -not $ReadOnly -and -not $IsInfrastructure -and $Device.Present -eq $false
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
