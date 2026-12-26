param(
    [Parameter(Mandatory = $true)][string]$InputFile
)

$ErrorActionPreference = 'SilentlyContinue'
$utf8 = New-Object System.Text.UTF8Encoding($false)
[Console]::OutputEncoding = $utf8
$OutputEncoding = $utf8

$hiveDrives = @{
    'HKCU' = 'HKCU:'; 'HKEY_CURRENT_USER' = 'HKCU:';
    'HKLM' = 'HKLM:'; 'HKEY_LOCAL_MACHINE' = 'HKLM:';
    'HKU' = 'HKU:'; 'HKEY_USERS' = 'HKU:';
    'HKCR' = 'HKCR:'; 'HKEY_CLASSES_ROOT' = 'HKCR:';
    'HKCC' = 'HKCC:'; 'HKEY_CURRENT_CONFIG' = 'HKCC:'
}

$hiveEnums = @{
    'HKCU' = [Microsoft.Win32.RegistryHive]::CurrentUser;
    'HKEY_CURRENT_USER' = [Microsoft.Win32.RegistryHive]::CurrentUser;
    'HKLM' = [Microsoft.Win32.RegistryHive]::LocalMachine;
    'HKEY_LOCAL_MACHINE' = [Microsoft.Win32.RegistryHive]::LocalMachine;
    'HKU' = [Microsoft.Win32.RegistryHive]::Users;
    'HKEY_USERS' = [Microsoft.Win32.RegistryHive]::Users;
    'HKCR' = [Microsoft.Win32.RegistryHive]::ClassesRoot;
    'HKEY_CLASSES_ROOT' = [Microsoft.Win32.RegistryHive]::ClassesRoot;
    'HKCC' = [Microsoft.Win32.RegistryHive]::CurrentConfig;
    'HKEY_CURRENT_CONFIG' = [Microsoft.Win32.RegistryHive]::CurrentConfig
}

function Split-RegPath([string]$p) {
    $p = ([string]$p).Trim().TrimEnd('\')
    $idx = $p.IndexOf('\')
    if ($idx -lt 0) {
        $hive = $p.ToUpperInvariant()
        return @{ Hive = $hive; Sub = ''; Drive = $hiveDrives[$hive] }
    }
    $hive = $p.Substring(0, $idx).ToUpperInvariant()
    $sub = $p.Substring($idx + 1).Trim('\')
    return @{ Hive = $hive; Sub = $sub; Drive = $hiveDrives[$hive] }
}

function Test-SameOrChild([string]$child, [string]$parent) {
    if ($child.Equals($parent, [System.StringComparison]::OrdinalIgnoreCase)) { return $true }
    return $child.StartsWith($parent + '\', [System.StringComparison]::OrdinalIgnoreCase)
}

function Normalize-RegPath([string]$p) {
    $sp = Split-RegPath $p
    if (-not $sp.Hive) { return '' }
    $h = switch ($sp.Hive) {
        'HKEY_CURRENT_USER' { 'HKCU' }
        'HKEY_LOCAL_MACHINE' { 'HKLM' }
        'HKEY_USERS' { 'HKU' }
        'HKEY_CLASSES_ROOT' { 'HKCR' }
        'HKEY_CURRENT_CONFIG' { 'HKCC' }
        default { $sp.Hive }
    }
    if (-not $sp.Sub) { return $h }
    return "$h\$($sp.Sub)"
}

# Fast .NET registry check (avoids the slow PowerShell registry provider on non-existent keys).
function Get-OpenBaseKey([string]$hiveName) {
    $enum = $hiveEnums[$hiveName]
    if ($null -eq $enum) { return $null }
    try { return [Microsoft.Win32.RegistryKey]::OpenBaseKey($enum, [Microsoft.Win32.RegistryView]::Default) } catch { return $null }
}

function Test-RegValueExists([string]$normKeyPath, [string]$valueName) {
    $sp = Split-RegPath $normKeyPath
    $base = Get-OpenBaseKey $sp.Hive
    if ($null -eq $base) { return $false }
    $key = $null
    try {
        $key = if ($sp.Sub) { $base.OpenSubKey($sp.Sub, $false) } else { $base }
        if ($null -eq $key) { return $false }
        $val = $key.GetValue([string]$valueName, $null)
        if ($null -ne $val) { return $true }
        # Value exists but is an empty string / zero-length binary: GetValue returns '' or byte[] which are non-null.
        return $false
    } catch { return $false }
    finally {
        if ($null -ne $key -and -not [object]::ReferenceEquals($key, $base)) { try { $key.Dispose() } catch {} }
        if ($null -ne $base) { try { $base.Dispose() } catch {} }
    }
}

function Test-RegKeyExists([string]$normKeyPath) {
    $sp = Split-RegPath $normKeyPath
    $base = Get-OpenBaseKey $sp.Hive
    if ($null -eq $base) { return $false }
    $key = $null
    try {
        $key = if ($sp.Sub) { $base.OpenSubKey($sp.Sub, $false) } else { $base }
        return ($null -ne $key)
    } catch { return $false }
    finally {
        if ($null -ne $key -and -not [object]::ReferenceEquals($key, $base)) { try { $key.Dispose() } catch {} }
        if ($null -ne $base) { try { $base.Dispose() } catch {} }
    }
}

function Test-RegDetection([string]$rawKey) {
    $theKey = [string]$rawKey
    $valueName = $null
    $keyPath = $theKey
    $pipe = $theKey.LastIndexOf('|')
    if ($pipe -ge 0) {
        $keyPath = $theKey.Substring(0, $pipe)
        $valueName = $theKey.Substring($pipe + 1)
    }
    $sp = Split-RegPath $keyPath
    $base = Get-OpenBaseKey $sp.Hive
    if ($null -eq $base) { return $false }
    $key = $null
    try {
        $key = if ($sp.Sub) { $base.OpenSubKey($sp.Sub, $false) } else { $base }
        if ($null -eq $key) { return $false }
        if ($null -eq $valueName) { return $true }
        $val = $key.GetValue([string]$valueName, $null)
        return ($null -ne $val)
    } catch { return $false }
    finally {
        if ($null -ne $key -and -not [object]::ReferenceEquals($key, $base)) { try { $key.Dispose() } catch {} }
        if ($null -ne $base) { try { $base.Dispose() } catch {} }
    }
}

function Remove-TreeExcept([string]$drive, [string]$sub, [string]$normPath, [string[]]$exclusions) {
    $full = if ($sub) { "$drive\$sub" } else { $drive }
    try { $key = Get-Item -LiteralPath $full -ErrorAction Stop } catch { return }
    foreach ($vn in @($key.GetValueNames())) {
        try { Remove-ItemProperty -LiteralPath $full -Name $vn -ErrorAction SilentlyContinue } catch {}
    }
    foreach ($childName in @($key.GetSubKeyNames())) {
        $childSub = if ($sub) { "$sub\$childName" } else { $childName }
        $childNorm = $normPath + '\' + $childName
        $excludedSelf = $false
        $protectedBelow = $false
        foreach ($ex in $exclusions) {
            if (Test-SameOrChild $childNorm $ex) { $excludedSelf = $true; break }
            if (Test-SameOrChild $ex $childNorm) { $protectedBelow = $true }
        }
        if ($excludedSelf) { continue }
        $childFull = "$drive\$childSub"
        if ($protectedBelow) {
            Remove-TreeExcept $drive $childSub $childNorm $exclusions
        } else {
            try { Remove-Item -LiteralPath $childFull -Recurse -Force -ErrorAction SilentlyContinue } catch {}
        }
    }
}

try {
    $raw = [System.IO.File]::ReadAllText($InputFile, [System.Text.Encoding]::UTF8)
    $req = $raw | ConvertFrom-Json
    $action = [string]$req.action
    $results = New-Object System.Collections.ArrayList

    if ($action -eq 'detect') {
        foreach ($rawKey in @($req.keys)) {
            [void]$results.Add([bool](Test-RegDetection ([string]$rawKey)))
        }
        $resp = @{ ok = $true; results = @($results) }
    } elseif ($action -eq 'delete') {
        $commonExclusions = @()
        foreach ($ex in @($req.exclusions)) {
            $n = Normalize-RegPath ([string]$ex)
            if ($n) { $commonExclusions += $n }
        }
        foreach ($it in @($req.items)) {
            $exclusions = $commonExclusions
            foreach ($ex in @($it.exclusions)) {
                if (-not $ex) { continue }
                $n = Normalize-RegPath ([string]$ex)
                if ($n) { $exclusions += $n }
            }
            $itemPath = [string]$it.path
            $valueName = $it.value
            $norm = Normalize-RegPath $itemPath
            $deleted = $false
            if ($norm) {
                $isExcluded = $false
                foreach ($ex in $exclusions) {
                    if (Test-SameOrChild $norm $ex) { $isExcluded = $true; break }
                }
                if (-not $isExcluded) {
                    $sp = Split-RegPath $itemPath
                    if ($sp.Drive) {
                        $full = if ($sp.Sub) { "$($sp.Drive)\$($sp.Sub)" } else { $sp.Drive }
                        if ($null -ne $valueName) {
                            if (Test-RegValueExists $itemPath ([string]$valueName)) {
                                try {
                                    Remove-ItemProperty -LiteralPath $full -Name ([string]$valueName) -ErrorAction Stop
                                    $deleted = $true
                                } catch {}
                            }
                        } elseif (Test-Path -LiteralPath $full) {
                            $protected = @()
                            foreach ($ex in $exclusions) {
                                if ((Test-SameOrChild $ex $norm) -and (Test-RegKeyExists $ex)) { $protected += $ex }
                            }
                            try {
                                if ($protected.Count -eq 0) {
                                    Remove-Item -LiteralPath $full -Recurse -Force -ErrorAction Stop
                                    $deleted = $true
                                } else {
                                    Remove-TreeExcept $sp.Drive $sp.Sub $norm $protected
                                    $deleted = $true
                                }
                            } catch {}
                        }
                    }
                }
            }
            [void]$results.Add([bool]$deleted)
        }
        $resp = @{ ok = $true; results = @($results) }
    } else {
        $resp = @{ ok = $false; error = "Unknown action: $action"; results = @() }
    }

    $json = $resp | ConvertTo-Json -Compress -Depth 5
    if ($results.Count -eq 0) {
        if ($resp.ok) { $json = '{"ok":true,"results":[]}' }
        else {
            $msg = ([string]$resp.error) -replace '\\', '\\\\' -replace '"', '\"'
            $json = '{"ok":false,"results":[],"error":"' + $msg + '"}'
        }
    }
    [Console]::Out.WriteLine($json)
} catch {
    $msg = ([string]$_.Exception.Message) -replace '\\', '\\\\' -replace '"', '\"'
    [Console]::Out.WriteLine('{"ok":false,"results":[],"error":"' + $msg + '"}')
}
