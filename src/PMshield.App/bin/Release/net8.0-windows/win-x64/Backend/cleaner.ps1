# Windows WiFi and USB Connection History Eraser Backend
# Must be run as Administrator

param (
    [string]$Action,
    [string]$OptionsJson = "",
    [string]$ResultJson = "",
    [ValidateSet("All", "Wifi", "Usb")] [string]$ScanScope = "All"
)

$ScheduledWifi = $false

# If OptionsJson is provided, read options from JSON (more reliable than command-line args)
if ($OptionsJson -ne "" -and (Test-Path $OptionsJson)) {
    $opts = Get-Content -LiteralPath $OptionsJson -Raw -Encoding UTF8 | ConvertFrom-Json
    $ScheduledWifi = $opts.scheduledWifi -eq $true
    if ($opts.wifiIds)           { $WifiIds           = @($opts.wifiIds) }
    if ($opts.usbInstanceIds)    { $UsbInstanceIds     = @($opts.usbInstanceIds) }
    if ($opts.clearPrefetch)     { $ClearPrefetch      = $true }
    if ($opts.clearRecent)      { $ClearRecent       = $true }
    if ($opts.clearOpenSaveMRU)  { $ClearOpenSaveMRU   = $true }
    if ($opts.clearShellBags)   { $ClearShellBags    = $true }
    if ($opts.clearSystemEvents) { $ClearSystemEvents = $true }
}

# Set Output Encoding to UTF-8
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$OutputEncoding = [System.Text.Encoding]::UTF8

# C# Code to enable TakeOwnership privilege and grant FullControl
$definition = @"
using System;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using Microsoft.Win32;

public class RegSecurity {
    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool OpenProcessToken(IntPtr ProcessHandle, uint DesiredAccess, out IntPtr TokenHandle);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool CloseHandle(IntPtr hObject);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Auto)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool LookupPrivilegeValue(string lpSystemName, string lpName, out LUID lpLuid);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool AdjustTokenPrivileges(IntPtr TokenHandle, [MarshalAs(UnmanagedType.Bool)] bool DisableAllPrivileges, ref TOKEN_PRIVILEGES NewState, uint BufferLength, IntPtr PreviousState, IntPtr ReturnLength);

    [DllImport("advapi32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    public static extern int RegOpenKeyEx(IntPtr hKey, string lpSubKey, uint ulOptions, int samDesired, out IntPtr phkResult);

    [DllImport("advapi32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    public static extern int RegDeleteTree(IntPtr hKey, string lpSubKey);

    [DllImport("advapi32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    public static extern int RegDeleteKey(IntPtr hKey, string lpSubKey);

    [DllImport("advapi32.dll", SetLastError = true)]
    public static extern int RegCloseKey(IntPtr hKey);

    private static readonly IntPtr HKEY_LOCAL_MACHINE = new IntPtr(unchecked((int)0x80000002));
    private static readonly IntPtr HKEY_CURRENT_USER  = new IntPtr(unchecked((int)0x80000001));

    private const uint REG_OPTION_BACKUP_RESTORE = 0x00000004;
    private const int KEY_ALL_ACCESS = 0xF003F;

    [StructLayout(LayoutKind.Sequential)]
    public struct LUID {
        public uint LowPart;
        public int HighPart;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct TOKEN_PRIVILEGES {
        public uint PrivilegeCount;
        public LUID Luid;
        public uint Attributes;
    }

    public static bool EnablePrivilege(string privilege) {
        IntPtr hToken;
        if (!OpenProcessToken(System.Diagnostics.Process.GetCurrentProcess().Handle, 0x0020 | 0x0008, out hToken)) return false;
        LUID luid;
        if (!LookupPrivilegeValue(null, privilege, out luid)) { CloseHandle(hToken); return false; }
        TOKEN_PRIVILEGES tp;
        tp.PrivilegeCount = 1;
        tp.Luid = luid;
        tp.Attributes = 0x00000002; // SE_PRIVILEGE_ENABLED
        bool result = AdjustTokenPrivileges(hToken, false, ref tp, 0, IntPtr.Zero, IntPtr.Zero);
        CloseHandle(hToken);
        return result;
    }

    public static void TakeOwnership(string keyPath) {
        RegistryKey key = null;
        string subKey = "";
        
        if (keyPath.StartsWith("HKEY_LOCAL_MACHINE\\")) {
            key = Registry.LocalMachine;
            subKey = keyPath.Substring(19);
        } else if (keyPath.StartsWith("HKEY_CURRENT_USER\\")) {
            key = Registry.CurrentUser;
            subKey = keyPath.Substring(18);
        } else {
            return;
        }

        EnablePrivilege("SeTakeOwnershipPrivilege");
        EnablePrivilege("SeRestorePrivilege");
        EnablePrivilege("SeBackupPrivilege");

        // 1. Take ownership using RegistryRights.TakeOwnership (Default permission check, avoiding ReadWriteSubTree error)
        try {
            using (RegistryKey targetKey = key.OpenSubKey(subKey, RegistryKeyPermissionCheck.Default, RegistryRights.TakeOwnership)) {
                if (targetKey != null) {
                    RegistrySecurity security = new RegistrySecurity();
                    System.Security.Principal.NTAccount adminAccount = new System.Security.Principal.NTAccount("Administrators");
                    security.SetOwner(adminAccount);
                    targetKey.SetAccessControl(security);
                }
            }
        } catch {}

        // 2. Grant permissions using RegistryRights.ChangePermissions
        try {
            using (RegistryKey targetKey = key.OpenSubKey(subKey, RegistryKeyPermissionCheck.Default, RegistryRights.ChangePermissions)) {
                if (targetKey != null) {
                    RegistrySecurity security = new RegistrySecurity();
                    RegistryAccessRule rule = new RegistryAccessRule("Administrators", RegistryRights.FullControl, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow);
                    security.ResetAccessRule(rule);
                    targetKey.SetAccessControl(security);
                }
            }
        } catch {}
    }

    public static bool DeleteRegistryTree(string keyPath) {
        EnablePrivilege("SeTakeOwnershipPrivilege");
        EnablePrivilege("SeRestorePrivilege");
        EnablePrivilege("SeBackupPrivilege");

        IntPtr rootKey = IntPtr.Zero;
        string subKey = "";
        if (keyPath.StartsWith("HKEY_LOCAL_MACHINE\\", StringComparison.OrdinalIgnoreCase)) {
            rootKey = HKEY_LOCAL_MACHINE;
            subKey = keyPath.Substring(19);
        } else if (keyPath.StartsWith("HKEY_CURRENT_USER\\", StringComparison.OrdinalIgnoreCase)) {
            rootKey = HKEY_CURRENT_USER;
            subKey = keyPath.Substring(18);
        } else {
            return false;
        }

        int lastSlash = subKey.LastIndexOf('\\');
        if (lastSlash > 0) {
            string parent = subKey.Substring(0, lastSlash);
            string child = subKey.Substring(lastSlash + 1);

            IntPtr hParent;
            int rc = RegOpenKeyEx(rootKey, parent, REG_OPTION_BACKUP_RESTORE, KEY_ALL_ACCESS, out hParent);
            if (rc == 0 && hParent != IntPtr.Zero) {
                rc = RegDeleteTree(hParent, child);
                if (rc != 0) {
                    RegDeleteKey(hParent, child);
                }
                RegCloseKey(hParent);
                if (rc == 0) return true;
            }
        }

        TakeOwnership(keyPath);
        return false;
    }
}

"@

# Helper to load the C# code
try {
    Add-Type -TypeDefinition $definition -ErrorAction SilentlyContinue
} catch {}

# Function to convert PowerShell registry provider path to a standard HKEY_... path
function Get-StandardRegistryPath {
    param([string]$path)
    $cleanPath = $path
    if ($cleanPath -like "*::*") {
        $cleanPath = ($cleanPath -split "::")[-1]
    }
    $cleanPath = $cleanPath.Replace("HKLM:\", "HKEY_LOCAL_MACHINE\").Replace("HKCU:\", "HKEY_CURRENT_USER\")
    $cleanPath = $cleanPath.Replace("HKLM\", "HKEY_LOCAL_MACHINE\").Replace("HKCU\", "HKEY_CURRENT_USER\")
    return $cleanPath
}

# Function to iteratively take registry ownership and grant permission (prevents CallDepthOverflow)
function Set-RegistryPermissionsRecursive {
    param([string]$regPath)
    if (-not $regPath) { return }
    
    $queue = New-Object System.Collections.Generic.Queue[string]
    $queue.Enqueue($regPath)
    $visited = New-Object System.Collections.Generic.HashSet[string]
    
    while ($queue.Count -gt 0) {
        $curr = $queue.Dequeue()
        if (-not $visited.Add($curr)) { continue }
        
        $stdPath = Get-StandardRegistryPath $curr
        try {
            [RegSecurity]::TakeOwnership($stdPath)
        } catch {}
        
        if (Test-Path $curr) {
            $subkeys = Get-ChildItem -Path $curr -ErrorAction SilentlyContinue
            if ($subkeys) {
                foreach ($sub in $subkeys) {
                    if ($sub.PSPath -and -not $visited.Contains($sub.PSPath)) {
                        $queue.Enqueue($sub.PSPath)
                    }
                }
            }
        }
    }
}

# Execute Main Logic
if ($Action -eq "Scan") {
    $result = @{}
    if ($ScanScope -ne 'Usb') {
        . (Join-Path $PSScriptRoot 'wifi-history.ps1')
        try { $result = Get-WifiInventory }
        catch { $result.wifiError = $_.Exception.Message }
    }
    if ($ScanScope -ne 'Wifi') {
        . (Join-Path $PSScriptRoot 'usb-history.ps1')
        try { $result.usb = @(Get-USBHistory) }
        catch { $result.usbError = $_.Exception.Message }
    }
    Write-Output ($result | ConvertTo-Json -Depth 5 -Compress)
}
elseif ($Action -eq "Clean") {
    $logOutput = @()
    
    $wifiCleanup = $null
    $wifiError = $null
    if ($WifiIds.Count -gt 0) {
        . (Join-Path $PSScriptRoot 'wifi-history.ps1')
        try { $wifiCleanup = Remove-WifiEntries $WifiIds -Scheduled:$ScheduledWifi }
        catch { $wifiError = $_.Exception.Message }
    }

    $usbCleanup = $null
    $usbError = $null
    if ($UsbInstanceIds.Count -gt 0) {
        . (Join-Path $PSScriptRoot 'usb-history.ps1')
        try { $usbCleanup = Remove-USBHistoryEntries $UsbInstanceIds }
        catch { $usbError = $_.Exception.Message }
    }

    $activityErrors = @()
    # 7. Clean Prefetch Files & User Run Traces
    if ($ClearPrefetch) {
        Write-Host "Clearing Windows Prefetch files..."; $logOutput += "Clearing Windows Prefetch files..."
        $prefetchPath = Join-Path $env:SystemRoot "Prefetch"
        if (Test-Path $prefetchPath) {
            $pfFiles = Get-ChildItem -Path "$prefetchPath\*.pf" -ErrorAction SilentlyContinue
            foreach ($file in $pfFiles) {
                Remove-Item -LiteralPath $file.FullName -Force -ErrorAction SilentlyContinue -ErrorVariable +activityErrors
            }
            if ((Get-ChildItem -Path "$prefetchPath\*.pf" -ErrorAction SilentlyContinue).Count -eq 0) {
                Write-Host "All Prefetch files cleared successfully."; $logOutput += "All Prefetch files cleared successfully."
            } else {
                Write-Host "Some Prefetch files could not be deleted (locked by system)."; $logOutput += "Some Prefetch files could not be deleted (locked by system)."
            }
        }
        
        # Clean UserAssist (Records run history of exe/files)
        Write-Host "Clearing UserAssist run traces..."; $logOutput += "Clearing UserAssist run traces..."
        $userAssistPath = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\UserAssist"
        if (Test-Path $userAssistPath) {
            Remove-Item -Path "$userAssistPath\*" -Recurse -Force -ErrorAction SilentlyContinue -ErrorVariable +activityErrors
        }

        # Clean MuiCache (Records names of run applications)
        Write-Host "Clearing MuiCache application names cache..."; $logOutput += "Clearing MuiCache application names cache..."
        $muiCachePath = "HKCU:\Software\Classes\Local Settings\Software\Microsoft\Windows\Shell\MuiCache"
        if (Test-Path $muiCachePath) {
            # Clear all values under MuiCache key except LangID
            Get-Item -Path $muiCachePath -ErrorAction SilentlyContinue | ForEach-Object {
                $_.GetValueNames() | ForEach-Object {
                    if ($_ -ne "LangID") {
                        Remove-ItemProperty -Path $muiCachePath -Name $_ -Force -ErrorAction SilentlyContinue -ErrorVariable +activityErrors
                    }
                }
            }
        }

        # Clean Minidump files (Blue Screen logs)
        Write-Host "Clearing Windows Minidump files (Blue Screen logs)..."; $logOutput += "Clearing Windows Minidump files (Blue Screen logs)..."
        $minidumpPath = Join-Path $env:SystemRoot "Minidump"
        if (Test-Path $minidumpPath) {
            Remove-Item -Path "$minidumpPath\*.dmp" -Force -ErrorAction SilentlyContinue -ErrorVariable +activityErrors
        }
        if (Test-Path "$env:SystemRoot\MEMORY.DMP") {
            Remove-Item -Path "$env:SystemRoot\MEMORY.DMP" -Force -ErrorAction SilentlyContinue -ErrorVariable +activityErrors
        }
    }

    # 8. Clean Recent Files & RecentDocs Registry
    if ($ClearRecent) {
        Write-Host "Clearing Recent files history..."; $logOutput += "Clearing Recent files history..."
        $recentPath = "$env:APPDATA\Microsoft\Windows\Recent"
        if (Test-Path $recentPath) {
            Remove-Item -Path "$recentPath\*" -Recurse -Force -ErrorAction SilentlyContinue -ErrorVariable +activityErrors
            Write-Host "Recent files history folder cleared."; $logOutput += "Recent files history folder cleared."
        }

        # Clean RecentDocs Registry (Traces of files opened in Explorer)
        Write-Host "Clearing RecentDocs registry history..."; $logOutput += "Clearing RecentDocs registry history..."
        $recentDocsPath = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\RecentDocs"
        if (Test-Path $recentDocsPath) {
            Remove-Item -Path $recentDocsPath -Recurse -Force -ErrorAction SilentlyContinue -ErrorVariable +activityErrors
        }
    }

    # 9. Clean Open/Save MRU Registry & RunMRU
    if ($ClearOpenSaveMRU) {
        Write-Host "Clearing Open/Save dialog-box history..."; $logOutput += "Clearing Open/Save dialog-box history..."
        $mruKeys = @(
            "HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\ComDlg32\OpenSaveMRU",
            "HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\ComDlg32\OpenSavePidlMRU",
            "HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\ComDlg32\LastVisitedPidlMRU",
            "HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\ComDlg32\LastVisitedPidlMRULegacy",
            "HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\RunMRU" # Run dialog history
        )
        foreach ($key in $mruKeys) {
            if (Test-Path $key) {
                Remove-Item -Path $key -Recurse -Force -ErrorAction SilentlyContinue -ErrorVariable +activityErrors
                Write-Host "Cleared registry key: $key"; $logOutput += "Cleared registry key: $key"
            }
        }
    }

    # 10. Clean Shell Bags Registry
    if ($ClearShellBags) {
        Write-Host "Clearing Explorer Shell Bags folder view history..."; $logOutput += "Clearing Explorer Shell Bags folder view history..."
        
        # Kill explorer.exe first to release registry lock on ShellBags
        $explorerRunning = Get-Process -Name "explorer" -ErrorAction SilentlyContinue | Where-Object { $_.SessionId -eq [Diagnostics.Process]::GetCurrentProcess().SessionId }
        if ($explorerRunning) {
            Write-Host "Temporarily stopping Windows Explorer to release Registry locks..."; $logOutput += "Temporarily stopping Windows Explorer to release Registry locks..."
            $explorerRunning | Stop-Process -Force -ErrorAction SilentlyContinue -ErrorVariable +activityErrors
            Start-Sleep -Seconds 1
        }
        
        $sbKeys = @(
            "HKCU:\Software\Microsoft\Windows\ShellNoRoam\BagMRU",
            "HKCU:\Software\Microsoft\Windows\ShellNoRoam\Bags",
            "HKCU:\Software\Microsoft\Windows\Shell\BagMRU",
            "HKCU:\Software\Microsoft\Windows\Shell\Bags",
            "HKCU:\Software\Classes\Local Settings\Software\Microsoft\Windows\Shell\BagMRU",
            "HKCU:\Software\Classes\Local Settings\Software\Microsoft\Windows\Shell\Bags"
        )
        foreach ($key in $sbKeys) {
            if (Test-Path $key) {
                Remove-Item -Path $key -Recurse -Force -ErrorAction SilentlyContinue -ErrorVariable +activityErrors
                Write-Host "Cleared ShellBags registry key: $key"; $logOutput += "Cleared ShellBags registry key: $key"
            }
        }
        
        # Restart explorer.exe
        Write-Host "Restarting Windows Explorer..."; $logOutput += "Restarting Windows Explorer..."
        Start-Process explorer.exe -ErrorAction SilentlyContinue -ErrorVariable +activityErrors
    }

    # 11. Clean System Event Logs
    if ($ClearSystemEvents) {
        Write-Host "Clearing System, Application, Security, Setup and TaskScheduler Event Logs..."; $logOutput += "Clearing System, Application, Security, Setup and TaskScheduler Event Logs..."
        $systemLogs = @(
            "System", 
            "Application", 
            "Security", 
            "Setup", 
            "Microsoft-Windows-TaskScheduler/Operational", 
            "Microsoft-Windows-Diagnostics-Performance/Operational",
            "Microsoft-Windows-WLAN-AutoConfig/Operational",
            "Microsoft-Windows-Shell-Core/Operational"
        )
        foreach ($logName in $systemLogs) {
            & wevtutil cl "$logName" *>$null
            if ($LASTEXITCODE -ne 0) { $activityErrors += "Không thể xóa nhật ký $logName (mã $LASTEXITCODE)."; continue }
            Write-Host "Cleared event log: $logName"; $logOutput += "Cleared event log: $logName"
        }
    }

    Write-Host "Cleanup complete!"; $logOutput += "Cleanup complete!"
    
    # Return completion result in JSON format
    $result = @{
        status = "Success"
        logs = $logOutput
        errors = @($activityErrors | ForEach-Object { $_.ToString() })
    }
    if ($wifiCleanup) { $result.wifiCleanup = $wifiCleanup }
    if ($wifiError) {
        $result.status = 'Error'
        $result.message = $wifiError
    }
    if ($usbCleanup) { $result.usbCleanup = $usbCleanup }
    if ($usbError) {
        $result.status = 'Error'
        $result.message = $usbError
    }
    $json = $result | ConvertTo-Json -Depth 5 -Compress
    if ($ResultJson) {
        [IO.File]::WriteAllText($ResultJson, $json, [Text.UTF8Encoding]::new($false))
    } else {
        Write-Output $json
    }
}

