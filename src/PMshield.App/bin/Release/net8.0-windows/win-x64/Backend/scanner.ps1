param (
    [string]$Type = "activity",
    [string]$TargetPath = "",
    [string]$TargetName = "",
    [string]$SourceFilter = "ALL",
    [string]$ScanDepth = "QUICK", [string]$CarveDirectory = ""
)

$ErrorActionPreference = "SilentlyContinue"
# Force UTF-8 without BOM so Node.js can parse output cleanly
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
[Console]::OutputEncoding = $utf8NoBom
$OutputEncoding = $utf8NoBom

try {
    $thumbCarverCode = @"
using System;
using System.IO;
using System.Collections.Generic;

public class FastThumbCarver {
    public static List<string> CarveDb(string dbPath, string outDir, int maxFiles) {
        List<string> result = new List<string>();
        if (!File.Exists(dbPath)) return result;
        try {
            using (FileStream fs = new FileStream(dbPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) {
                byte[] buf = new byte[fs.Length];
                int bytesRead = fs.Read(buf, 0, (int)fs.Length);
                int len = bytesRead;
                int pos = 0;
                while (pos < len - 10 && result.Count < maxFiles) {
                    if (buf[pos] == 0xFF && buf[pos+1] == 0xD8 && buf[pos+2] == 0xFF) {
                        int end = pos + 4;
                        while (end < len - 1 && end < pos + 10000000) {
                            if (buf[end] == 0xFF && buf[end+1] == 0xD9) { end += 2; break; }
                            end++;
                        }
                        int jLen = end - pos;
                        if (jLen > 1000 && jLen < 10000000) {
                            byte[] jData = new byte[jLen];
                            Buffer.BlockCopy(buf, pos, jData, 0, jLen);
                            string fName = "thumb_" + Path.GetFileNameWithoutExtension(dbPath) + "_" + pos + ".jpg";
                            string outPath = Path.Combine(outDir, fName);
                            File.WriteAllBytes(outPath, jData);
                            result.Add(outPath);
                            pos = end;
                            continue;
                        }
                    }
                    pos++;
                }
            }
        } catch {}
        return result;
    }
}
"@
    if (-not ([System.Management.Automation.PSTypeName]'FastThumbCarver').Type) {
        Add-Type -TypeDefinition $thumbCarverCode -Language CSharp
    }
} catch {}

function Get-NativeActivity {
    $results = @()
    
    # Try using LastActivityView.exe if available
    $exePath = Join-Path $PSScriptRoot "lastactivityview\LastActivityView.exe"
    $tempCsv = Join-Path $env:TEMP ("pmshield-activity-" + [Guid]::NewGuid().ToString("N") + ".csv")
    $hasRunExe = $false

    if (Test-Path $exePath) {
        try {
            # Run the tool to export activities to CSV
            $process = Start-Process -FilePath $exePath -WorkingDirectory (Split-Path -Parent $tempCsv) -ArgumentList "/scomma `"$tempCsv`"" -NoNewWindow -PassThru -ErrorAction Stop
            if (-not $process.WaitForExit(15000)) { $process.Kill(); throw "LastActivityView timeout" }
            
            if (Test-Path $tempCsv) {
                # Import CSV. NirSoft CSV might be in UTF-8 or Default encoding.
                $csvData = Import-Csv -Path $tempCsv -ErrorAction SilentlyContinue
                if ($csvData) {
                    $hasRunExe = $true
                    $count = 0
                    $ignorePatterns = @(
                        "PMshield",
                        "PrivacyShield.exe",
                        "POWERSHELL",
                        "CMD.EXE",
                        "CONHOST.EXE",
                        "WEVTUTIL.EXE",
                        "TASKKILL.EXE",
                        "LASTACTIVITYVIEW",
                        "CONSENT.EXE",
                        "RG.EXE",
                        "CSC.EXE",
                        "CVTRES.EXE",
                        "temp_activity.csv",
                        "temp_check.csv",
                        "cleaner.ps1",
                        "scanner.ps1",
                        "test_scan.ps1",
                        "test_elevated_scan.ps1",
                        "check_activities.ps1"
                    )
                    foreach ($row in $csvData) {
                        if ($count -ge 500) { break }
                        
                        # Filter out Software Installation (representing permanent installed app registry entries)
                        if ($row."Description" -eq "Software Installation") { continue }
                        
                        # Filter out our own processes and temporary files
                        $shouldIgnore = $false
                        foreach ($pat in $ignorePatterns) {
                            if ($row.Filename -match [regex]::Escape($pat) -or $row."Full Path" -match [regex]::Escape($pat)) {
                                $shouldIgnore = $true
                                break
                            }
                        }
                        if ($shouldIgnore) { continue }

                        $results += [PSCustomObject]@{
                            Time     = $row."Action Time"
                            Action   = $row."Description"
                            Filename = $row."Filename"
                            Path     = $row."Full Path"
                        }
                        $count++
                    }
                }
            }
        } catch {
            $hasRunExe = $false
        } finally {
            Remove-Item -LiteralPath $tempCsv -Force -ErrorAction SilentlyContinue
        }
    }

    # Fallback to scanning Recent Files if LastActivityView.exe fails or is not found
    if (-not $hasRunExe) {
        $recentPath = "$env:APPDATA\Microsoft\Windows\Recent"
        if (Test-Path $recentPath) {
            $files = Get-ChildItem -Path $recentPath -File | Sort-Object LastWriteTime -Descending | Select-Object -First 500
            $ignorePatterns = @(
                "PMshield",
                "PrivacyShield.exe",
                "POWERSHELL",
                "CMD.EXE",
                "CONHOST.EXE",
                "WEVTUTIL.EXE",
                "TASKKILL.EXE",
                "LASTACTIVITYVIEW",
                "CONSENT.EXE",
                "RG.EXE",
                "CSC.EXE",
                "CVTRES.EXE"
            )
            foreach ($file in $files) {
                $shouldIgnore = $false
                foreach ($pat in $ignorePatterns) {
                    if ($file.Name -match [regex]::Escape($pat) -or $file.FullName -match [regex]::Escape($pat)) {
                        $shouldIgnore = $true
                        break
                    }
                }
                if ($shouldIgnore) { continue }

                $targetPath = $file.FullName
                try {
                    $wshShell = New-Object -ComObject WScript.Shell
                    $shortcut = $wshShell.CreateShortcut($file.FullName)
                    if ($shortcut.TargetPath) {
                        $targetPath = $shortcut.TargetPath
                    }
                } catch {}
                
                $results += [PSCustomObject]@{
                    Time     = $file.LastWriteTime.ToString("yyyy-MM-dd HH:mm:ss")
                    Action   = "File/Folder Open"
                    Filename = $file.Name.Replace(".lnk","")
                    Path     = $targetPath
                }
            }
        }
    }

    return ConvertTo-Json -InputObject @($results) -Compress -Depth 5
}

function Format-Bytes([int64]$bytes) {
    if ($bytes -le 0) { return "0 B" }
    $sizes = @("B", "KB", "MB", "GB", "TB")
    $order = [Math]::Min([int][Math]::Floor([Math]::Log($bytes, 1024)), 4)
    $num = [Math]::Round($bytes / [Math]::Pow(1024, $order), 2)
    return "$num $($sizes[$order])"
}

function Get-NativeRecycleBin {
    $results = @()
    $seenPaths = New-Object System.Collections.Generic.HashSet[string]

    # 1. Shell.Application COM scanner
    try {
        $shell = New-Object -ComObject Shell.Application
        $rb = $shell.Namespace(0xa)
        if ($rb) {
            foreach ($item in $rb.Items()) {
                $p = $item.Path
                if ($p -and $seenPaths.Add($p.ToLower())) {
                    $origLoc = $rb.GetDetailsOf($item, 1)
                    $dateDel = ($rb.GetDetailsOf($item, 2) -replace "[\u200E\u200F\u202A-\u202E\?]", "").Trim()
                    $sizeStr = $rb.GetDetailsOf($item, 3)
                    $typeStr = $rb.GetDetailsOf($item, 4)

                    $ext = [System.IO.Path]::GetExtension($p)
                    $displayName = $item.Name
                    if ($ext -and -not $displayName.EndsWith($ext, [System.StringComparison]::OrdinalIgnoreCase)) {
                        $displayName += $ext
                    }

                    $results += [PSCustomObject]@{
                        Name           = $displayName
                        PhysicalPath   = $p
                        OriginalFolder = if ($origLoc) { $origLoc } else { "Không rõ" }
                        DateDeleted    = if ($dateDel) { $dateDel } else { "Không rõ" }
                        Size           = $item.Size
                        FormattedSize  = if ($sizeStr) { $sizeStr } else { Format-Bytes $item.Size }
                        Type           = if ($typeStr) { $typeStr } else { "Tệp" }
                    }
                }
            }
        }
    } catch {}

    # 2. Comprehensive Multi-Drive \$Recycle.Bin FileSystem Scanner
    $drives = Get-PSDrive -PSProvider FileSystem | Where-Object { $_.Root -and (Test-Path $_.Root) }
    foreach ($drive in $drives) {
        $rbPath = Join-Path $drive.Root '$Recycle.Bin'
        if (-not (Test-Path $rbPath)) { continue }

        $rFiles = Get-ChildItem -Path $rbPath -Recurse -Force -ErrorAction SilentlyContinue | Where-Object { $_.Name -like '$R*' }
        foreach ($rFile in $rFiles) {
            $p = $rFile.FullName
            if (-not $seenPaths.Add($p.ToLower())) { continue }

            $parentDir = Split-Path -Parent $p
            $iName = '$I' + $rFile.Name.Substring(2)
            $iPath = Join-Path $parentDir $iName

            $origPath = $null
            $dateDel = $rFile.LastWriteTime.ToString("yyyy-MM-dd HH:mm:ss")
            $size = if ($rFile.PSIsContainer) { 0 } else { $rFile.Length }

            if (Test-Path $iPath) {
                try {
                    $bytes = [System.IO.File]::ReadAllBytes($iPath)
                    if ($bytes.Length -ge 24) {
                        $version = [System.BitConverter]::ToInt64($bytes, 0)
                        $iSize = [System.BitConverter]::ToInt64($bytes, 8)
                        $fileTime = [System.BitConverter]::ToInt64($bytes, 16)
                        if ($fileTime -gt 0) {
                            try {
                                $dateDel = [DateTime]::FromFileTime($fileTime).ToString("yyyy-MM-dd HH:mm:ss")
                            } catch {}
                        }
                        if ($iSize -gt 0) { $size = $iSize }

                        if ($version -ge 2 -and $bytes.Length -ge 28) {
                            $charCount = [System.BitConverter]::ToInt32($bytes, 24)
                            $byteCount = [Math]::Min($charCount * 2, $bytes.Length - 28)
                            $origPath = [System.Text.Encoding]::Unicode.GetString($bytes, 28, $byteCount).Trim([char]0)
                        } else {
                            $origPath = [System.Text.Encoding]::Unicode.GetString($bytes, 24, $bytes.Length - 24).Trim([char]0)
                        }
                    }
                } catch {}
            }

            $displayName = $rFile.Name
            $origFolder = "Khong ro"
            if ($origPath) {
                try {
                    $displayName = [System.IO.Path]::GetFileName($origPath)
                    $origFolder = [System.IO.Path]::GetDirectoryName($origPath)
                } catch {}
            }

            $ext = [System.IO.Path]::GetExtension($displayName).Replace(".", "").ToUpper()
            if (-not $ext) {
                $ext = if ($rFile.PSIsContainer) { "FOLDER" } else { "FILE" }
            }

            $results += [PSCustomObject]@{
                Name           = $displayName
                PhysicalPath   = $p
                OriginalFolder = $origFolder
                DateDeleted    = $dateDel
                Size           = $size
                FormattedSize  = Format-Bytes $size
                Type           = $ext
            }
        }
    }

    if ($results.Count -eq 0) {
        return "[]"
    }
    $json = ConvertTo-Json -InputObject @($results) -Compress -Depth 5
    if ($results.Count -eq 1 -and -not $json.Trim().StartsWith("[")) {
        $json = "[$json]"
    }
    return $json
}

function Restore-NativeRecycleBinItem([string]$targetPath, [string]$targetName) {
    $r = $false
    try {
        $sid = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
        $driveRoot = [IO.Path]::GetPathRoot($targetPath)
        if ($driveRoot -and [IO.Path]::GetFileName($targetPath).StartsWith('$R')) {
            $ownBin = Join-Path $driveRoot ('$Recycle.Bin\' + $sid)
            $parent = Split-Path -Parent $targetPath
            if ($parent -ieq $ownBin) {
                $iPath = Join-Path $ownBin ('$I' + [IO.Path]::GetFileName($targetPath).Substring(2))
                $bytes = [IO.File]::ReadAllBytes($iPath)
                $version = [BitConverter]::ToInt64($bytes, 0)
                if ($version -ge 2) {
                    $pathBytes = [Math]::Min(([BitConverter]::ToInt32($bytes, 24) * 2), $bytes.Length - 28)
                    $origPath = [Text.Encoding]::Unicode.GetString($bytes, 28, $pathBytes).Trim([char]0)
                } else {
                    $origPath = [Text.Encoding]::Unicode.GetString($bytes, 24, $bytes.Length - 24).Trim([char]0)
                }
                if ($origPath -and [IO.Path]::GetPathRoot($origPath) -ieq $driveRoot) {
                    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($origPath)) | Out-Null
                    # Move methods fail if a destination already exists; do not overwrite it.
                    if ([IO.Directory]::Exists($targetPath)) {
                        [IO.Directory]::Move($targetPath, $origPath)
                    } else {
                        [IO.File]::Move($targetPath, $origPath)
                    }
                    $r = $true
                    Remove-Item -LiteralPath $iPath -Force -ErrorAction SilentlyContinue
                }
                Write-Output $(if ($r) { "TRUE" } else { "FALSE" })
                return
            }
        }

        # Shell fallback is matched by exact item path, never by a possibly duplicate name.
        $shell = New-Object -ComObject Shell.Application
        $rb = $shell.Namespace(10)
        $matches = @($rb.Items() | Where-Object { $_.Path -and $_.Path -ieq $targetPath })
        if ($matches.Count -eq 1) {
            $item = $matches[0]
            $folder = $rb.GetDetailsOf($item, 1)
            if ($folder -and $targetName -and -not (Test-Path -LiteralPath (Join-Path $folder $targetName))) {
                $item.InvokeVerb('undelete')
                Start-Sleep -Milliseconds 500
                $r = -not @($rb.Items() | Where-Object { $_.Path -ieq $targetPath }).Count
            }
        }
    } catch {}
    Write-Output $(if ($r) { "TRUE" } else { "FALSE" })
}

function Get-DeepRecoverableFiles([string]$driveRoot, [string]$category) {
    $results = @()
    $seen = New-Object System.Collections.Generic.HashSet[string]
    if (-not $driveRoot) { $driveRoot = "C:\" }

    # 1. Recoverable items in \$Recycle.Bin on this drive
    $rbPath = Join-Path $driveRoot '$Recycle.Bin'
    if (Test-Path $rbPath) {
        $rFiles = Get-ChildItem -Path $rbPath -Recurse -Force -ErrorAction SilentlyContinue | Where-Object { $_.Name -like '$R*' }
        foreach ($r in $rFiles) {
            $p = $r.FullName
            if (-not $seen.Add($p.ToLower())) { continue }
            $parent = Split-Path -Parent $p
            $iPath = Join-Path $parent ('$I' + $r.Name.Substring(2))
            $origName = $r.Name
            $origFolder = "Khong ro"
            $dateDel = $r.LastWriteTime.ToString("yyyy-MM-dd HH:mm:ss")
            $size = if ($r.PSIsContainer) { 0 } else { $r.Length }

            if (Test-Path $iPath) {
                try {
                    $bytes = [System.IO.File]::ReadAllBytes($iPath)
                    if ($bytes.Length -ge 24) {
                        $version = [System.BitConverter]::ToInt64($bytes, 0)
                        $iSize = [System.BitConverter]::ToInt64($bytes, 8)
                        $fileTime = [System.BitConverter]::ToInt64($bytes, 16)
                        if ($fileTime -gt 0) {
                            try { $dateDel = [DateTime]::FromFileTime($fileTime).ToString("yyyy-MM-dd HH:mm:ss") } catch {}
                        }
                        if ($iSize -gt 0) { $size = $iSize }
                        if ($version -ge 2 -and $bytes.Length -ge 28) {
                            $cCount = [System.BitConverter]::ToInt32($bytes, 24)
                            $bCount = [Math]::Min($cCount * 2, $bytes.Length - 28)
                            $origPath = [System.Text.Encoding]::Unicode.GetString($bytes, 28, $bCount).Trim([char]0)
                        } else {
                            $origPath = [System.Text.Encoding]::Unicode.GetString($bytes, 24, $bytes.Length - 24).Trim([char]0)
                        }
                        if ($origPath) {
                            $origName = [System.IO.Path]::GetFileName($origPath)
                            $origFolder = [System.IO.Path]::GetDirectoryName($origPath)
                        }
                    }
                } catch {}
            }

            $ext = [System.IO.Path]::GetExtension($origName).Replace(".", "").ToUpper()
            if (-not $ext) { $ext = if ($r.PSIsContainer) { "FOLDER" } else { "FILE" } }

            $matchCat = $true
            if ($category -eq "DOCS") {
                $matchCat = $ext -in @("DOCX", "DOC", "PDF", "XLSX", "XLS", "PPTX", "PPT", "TXT")
            } elseif ($category -eq "MEDIA") {
                $matchCat = $ext -in @("JPG", "JPEG", "PNG", "MP4", "MOV", "AVI", "MKV", "GIF")
            } elseif ($category -eq "ARCHIVE") {
                $matchCat = $ext -in @("ZIP", "RAR", "7Z", "TAR", "GZ")
            }

            if ($matchCat) {
                $results += [PSCustomObject]@{
                    Name          = $origName
                    PhysicalPath  = $p
                    Type          = $ext
                    Size          = $size
                    FormattedSize = Format-Bytes $size
                    DateModified  = $dateDel
                    Location      = $origFolder
                    Status        = "Ready for recovery (Recycle Bin/Sector)"
                }
            }
        }
    }

    # 2. Check Recent deleted files in user profile on this drive if drive is C:
    if ($driveRoot.StartsWith("C", [System.StringComparison]::OrdinalIgnoreCase)) {
        $recentPath = "$env:APPDATA\Microsoft\Windows\Recent"
        if (Test-Path $recentPath) {
            $recents = Get-ChildItem -Path $recentPath -File -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 60
            foreach ($rf in $recents) {
                $targetBase = $rf.Name
                if ($targetBase.EndsWith(".lnk", [System.StringComparison]::OrdinalIgnoreCase)) {
                    $targetBase = $targetBase.Substring(0, $targetBase.Length - 4)
                }
                $rawExt = [System.IO.Path]::GetExtension($targetBase).Replace(".", "").ToUpper()
                $ext = if ($rawExt -match '^[A-Z0-9]{2,6}$') { $rawExt } else { "LNK" }
                
                $matchCat = $true
                if ($category -eq "DOCS") {
                    $matchCat = $ext -in @("DOCX", "DOC", "PDF", "XLSX", "XLS", "PPTX", "PPT", "TXT")
                } elseif ($category -eq "MEDIA") {
                    $matchCat = $ext -in @("JPG", "JPEG", "PNG", "MP4", "MOV", "AVI", "MKV", "GIF")
                } elseif ($category -eq "ARCHIVE") {
                    $matchCat = $ext -in @("ZIP", "RAR", "7Z", "TAR", "GZ")
                }

                if ($matchCat -and $seen.Add($rf.FullName.ToLower())) {
                    $results += [PSCustomObject]@{
                        Name          = $rf.Name.Replace(".lnk", "")
                        PhysicalPath  = $rf.FullName
                        Type          = $ext
                        Size          = $rf.Length
                        FormattedSize = Format-Bytes $rf.Length
                        DateModified  = $rf.LastWriteTime.ToString("yyyy-MM-dd HH:mm:ss")
                        Location      = $rf.FullName
                        Status        = "Recent/MFT Trace"
                    }
                }
            }
        }
    }

    if ($results.Count -eq 0) {
        return "[]"
    }
    $json = ConvertTo-Json -InputObject @($results) -Compress -Depth 5
    if ($results.Count -eq 1 -and -not $json.Trim().StartsWith("[")) {
        $json = "[$json]"
    }
    return $json
}

function Get-UnifiedRecoveryFiles([string]$sourceFilter, [string]$driveRoot, [string]$category) {
    $results = @()
    $seen = New-Object System.Collections.Generic.HashSet[string]
    if (-not $driveRoot) { $driveRoot = "C:\" }

    # 1. Recycle Bin items (if sourceFilter is ALL or RECYCLE)
    if ($sourceFilter -ne "DISK") {
        $rbJson = Get-NativeRecycleBin
        if ($rbJson -and $rbJson -ne "[]") {
            try {
                $rbItems = ConvertFrom-Json $rbJson
                foreach ($item in $rbItems) {
                    $ext = $item.Type
                    $matchCat = $true
                    if ($category -eq "DOCS") {
                        $matchCat = $ext -in @("DOCX", "DOC", "PDF", "XLSX", "XLS", "PPTX", "PPT", "TXT")
                    } elseif ($category -eq "MEDIA") {
                        $matchCat = $ext -in @("JPG", "JPEG", "PNG", "MP4", "MOV", "AVI", "MKV", "GIF")
                    } elseif ($category -eq "ARCHIVE") {
                        $matchCat = $ext -in @("ZIP", "RAR", "7Z", "TAR", "GZ")
                    }
                    if ($matchCat -and $seen.Add($item.PhysicalPath.ToLower())) {
                        $results += [PSCustomObject]@{
                            Name           = $item.Name
                            PhysicalPath   = $item.PhysicalPath
                            OriginalFolder = $item.OriginalFolder
                            DateModified   = $item.DateDeleted
                            Size           = $item.Size
                            FormattedSize  = $item.FormattedSize
                            Type           = $item.Type
                            Source         = "RECYCLE"
                            SourceLabel    = "Thung rac"
                            Status         = "Co the khoi phuc ve thu muc goc"
                        }
                    }
                }
            } catch {}
        }
    }

    # 2. Deep Recoverable / Recent / MFT items on disk (if sourceFilter is ALL or DISK)
    if ($sourceFilter -ne "RECYCLE") {
        $deepJson = Get-DeepRecoverableFiles -driveRoot $driveRoot -category $category
        if ($deepJson -and $deepJson -ne "[]") {
            try {
                $deepItems = ConvertFrom-Json $deepJson
                foreach ($item in $deepItems) {
                    if ($seen.Add($item.PhysicalPath.ToLower())) {
                        $results += [PSCustomObject]@{
                            Name           = $item.Name
                            PhysicalPath   = $item.PhysicalPath
                            OriginalFolder = $item.Location
                            DateModified   = $item.DateModified
                            Size           = $item.Size
                            FormattedSize  = $item.FormattedSize
                            Type           = $item.Type
                            Source         = "DISK"
                            SourceLabel    = "Dau vet dia"
                            Status         = $item.Status
                        }
                    }
                }
            } catch {}
        }
    }

    if ($results.Count -eq 0) {
        return "[]"
    }
    $json = ConvertTo-Json -InputObject @($results) -Compress -Depth 5
    if ($results.Count -eq 1 -and -not $json.Trim().StartsWith("[")) {
        $json = "[$json]"
    }
    return $json
}

function Stream-RecoveryFiles([string]$sourceFilter, [string]$driveRoot, [string]$category, [string]$depth) {
    $seen = New-Object System.Collections.Generic.HashSet[string]
    if (-not $driveRoot) { $driveRoot = "C:\" }
    $driveLetter = $driveRoot.Substring(0, 1).ToUpper()
    $drivePrefix = $driveLetter + ':\'

    # Tải danh sách lịch sử tệp đã bị xóa triệt để để không bao giờ hiển thị lại
    $shreddedHistoryFile = Join-Path $PSScriptRoot "shredded_history.json"
    $shreddedSet = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
    if (Test-Path -LiteralPath $shreddedHistoryFile) {
        try {
            $jsonContent = Get-Content -LiteralPath $shreddedHistoryFile -Raw -ErrorAction SilentlyContinue
            if ($jsonContent) {
                $parsed = $jsonContent | ConvertFrom-Json -ErrorAction SilentlyContinue
                if ($parsed) {
                    foreach ($it in $parsed) {
                        if ($it) { [void]$shreddedSet.Add($it.ToString().Trim()) }
                    }
                }
            }
        } catch {}
    }

    # Helper to check category filter
    function Test-CategoryMatch([string]$ext, [string]$cat) {
        if (-not $cat -or $cat -eq "ALL") { return $true }
        $images   = @("JPG", "JPEG", "PNG", "GIF", "BMP", "WEBP", "ICO", "TIF", "TIFF", "CDR", "PSD", "AI", "SVG", "RAW", "CR2", "NEF")
        $media    = @("MP4", "MKV", "AVI", "MOV", "WMV", "FLV", "MP3", "WAV", "FLAC", "AAC", "M4A", "OGG", "M4V", "3GP", "WEBM")
        $docs     = @("DOCX", "DOC", "PDF", "XLSX", "XLS", "PPTX", "PPT", "TXT", "RTF", "CSV", "MD", "XML", "HTML", "LOG", "JSON", "EPUB")
        $archives = @("ZIP", "RAR", "7Z", "TAR", "GZ", "ISO", "BZ2", "XZ", "CAB", "DMG", "TGZ")
        switch ($cat) {
            "PICTURE" { return $ext -in $images }
            "MEDIA" { return $ext -in $media }
            "VISUAL" { return $ext -in ($images + $media) }
            "DOCS" { return $ext -in $docs }
            "ARCHIVE" { return $ext -in $archives }
            "DOCUMENTS_ARCHIVES" { return $ext -in ($docs + $archives) }
            default { return $true }
        }
    }

    # Helper to emit streaming item
    function Emit-StreamItem([string]$name, [string]$pPath, [string]$origFolder, [string]$dateMod, [long]$size, [string]$fmtSize, [string]$ext, [string]$source, [string]$layer, [string]$status) {
        if (-not $name) { return }

        # Bỏ qua hoàn toàn mọi tệp đã từng được người dùng xóa triệt để
        if ($pPath -and $shreddedSet.Contains($pPath)) {
            return
        }

        $key = if ($pPath) { $pPath.ToLowerInvariant() } else { $null }
        if (-not $key -or $seen.Add($key)) {
            if (-not $fmtSize) { $fmtSize = Format-Bytes $size }
            $obj = [PSCustomObject]@{
                Name           = $name
                PhysicalPath   = $pPath
                OriginalFolder = $origFolder
                DateModified   = $dateMod
                Size           = $size
                FormattedSize  = $fmtSize
                Type           = $ext
                Source         = $source
                SourceLabel    = if ($source -eq "RECYCLE") { "Thùng rác" } elseif ($source -eq "MFT") { "MFT Journal" } elseif ($source -eq "ZALO") { "Dữ liệu Zalo" } else { "Dấu vết đĩa" }
                ScanLayer      = $layer
                Status         = $status
            }
            Write-Output ("ITEM:" + (ConvertTo-Json -InputObject $obj -Compress))
        }
    }

    if ($sourceFilter -in @("ALL", "RECYCLE")) {
        Write-Output "STAGE:recycle"
        $sid = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
        $rbBase = Join-Path $drivePrefix ('$Recycle.Bin\' + $sid)
        if (Test-Path -LiteralPath $rbBase) {
            $allRFiles = Get-ChildItem -LiteralPath $rbBase -Force -ErrorAction SilentlyContinue
            
            # 1. Quét các tệp còn trong Thùng rác ($R*)
            foreach ($f in $allRFiles) {
                if ($f.Name -like "`$R*") {
                    $iPath = Join-Path $rbBase ("`$I" + $f.Name.Substring(2))
                    $origName = $f.Name
                    $origFolder = $drivePrefix
                    $size = $f.Length
                    $dateDel = $f.LastWriteTime.ToString("yyyy-MM-dd HH:mm:ss")
                    if (Test-Path $iPath) {
                        try {
                            $bytes = [System.IO.File]::ReadAllBytes($iPath)
                            if ($bytes.Length -ge 28) {
                                $version = [System.BitConverter]::ToInt64($bytes, 0)
                                $iSize = [System.BitConverter]::ToInt64($bytes, 8)
                                $fileTime = [System.BitConverter]::ToInt64($bytes, 16)
                                if ($fileTime -gt 0) {
                                    try { $dateDel = [DateTime]::FromFileTime($fileTime).ToString("yyyy-MM-dd HH:mm:ss") } catch {}
                                }
                                if ($iSize -gt 0) { $size = $iSize }
                                $offset = if ([BitConverter]::ToInt64($bytes, 0) -ge 2) { 28 } else { 24 }
                                $rawPath = [Text.Encoding]::Unicode.GetString($bytes, $offset, $bytes.Length - $offset).Trim([char]0)
                                if ($rawPath) {
                                    $origName = [System.IO.Path]::GetFileName($rawPath)
                                    $origFolder = [System.IO.Path]::GetDirectoryName($rawPath)
                                }
                            }
                        } catch {}
                    }
                    $ext = [System.IO.Path]::GetExtension($origName).Replace(".", "").ToUpper()
                    if (-not $ext) { $ext = if ($f.PSIsContainer) { "FOLDER" } else { "FILE" } }

                    if (Test-CategoryMatch $ext $category) {
                        Emit-StreamItem -name $origName -pPath $f.FullName -origFolder $origFolder -dateMod $dateDel -size $size -fmtSize "" -ext $ext -source "RECYCLE" -layer "Tầng 1 - Thùng rác" -status "Có thể khôi phục"
                    }
                }
            }

            # 2. Quét các tệp VỪA XÓA KHỎI THÙNG RÁC (Dấu vết chỉ mục $I mồ côi)
            foreach ($f in $allRFiles) {
                if (-not $f.PSIsContainer -and $f.Name -like "`$I*") {
                    $rName = "`$R" + $f.Name.Substring(2)
                    $rPath = Join-Path $rbBase $rName
                    # Nếu không còn file $R tương ứng -> tệp đã bị xóa vĩnh viễn khỏi Thùng rác
                    if (-not (Test-Path $rPath)) {
                        $origName = $f.Name
                        $origFolder = $drivePrefix
                        $size = 0
                        $dateDel = $f.LastWriteTime.ToString("yyyy-MM-dd HH:mm:ss")
                        try {
                            $bytes = [System.IO.File]::ReadAllBytes($f.FullName)
                            if ($bytes.Length -ge 28) {
                                $iSize = [System.BitConverter]::ToInt64($bytes, 8)
                                $fileTime = [System.BitConverter]::ToInt64($bytes, 16)
                                if ($fileTime -gt 0) {
                                    try { $dateDel = [DateTime]::FromFileTime($fileTime).ToString("yyyy-MM-dd HH:mm:ss") } catch {}
                                }
                                if ($iSize -gt 0) { $size = $iSize }
                                $offset = if ([BitConverter]::ToInt64($bytes, 0) -ge 2) { 28 } else { 24 }
                                $rawPath = [Text.Encoding]::Unicode.GetString($bytes, $offset, $bytes.Length - $offset).Trim([char]0)
                                if ($rawPath) {
                                    $origName = [System.IO.Path]::GetFileName($rawPath)
                                    $origFolder = [System.IO.Path]::GetDirectoryName($rawPath)
                                }
                            }
                        } catch {}

                        $ext = [System.IO.Path]::GetExtension($origName).Replace(".", "").ToUpper()
                        if (-not $ext) { $ext = "FILE" }

                        if (Test-CategoryMatch $ext $category) {
                            Emit-StreamItem -name $origName -pPath $f.FullName -origFolder $origFolder -dateMod $dateDel -size $size -fmtSize "" -ext $ext -source "RECYCLE" -layer "Tầng 1 - Dấu vết Thùng rác" -status "Đã xóa khỏi Thùng rác (Còn dấu vết chỉ mục $I)"
                        }
                    }
                }
            }
        }

        # Shell Recycle Bin
        try {
            $shell = New-Object -ComObject Shell.Application
            $recycleBin = $shell.Namespace(10)
            if ($recycleBin) {
                foreach ($item in $recycleBin.Items()) {
                    $name = $item.Name
                    $pPath = $item.Path
                    $origFolder = $recycleBin.GetDetailsOf($item, 1)
                    $dateDel = $recycleBin.GetDetailsOf($item, 2)
                    $sizeStr = $recycleBin.GetDetailsOf($item, 3)
                    
                    # Lọc theo ổ đĩa nếu có thông tin đường dẫn gốc
                    $isTargetDrive = $true
                    if ($origFolder -and -not $origFolder.StartsWith("${driveLetter}:", [System.StringComparison]::OrdinalIgnoreCase)) {
                        $isTargetDrive = $false
                    }

                    if ($isTargetDrive) {
                        $ext = [System.IO.Path]::GetExtension($name).Replace(".", "").ToUpper()
                        if (-not $ext) { $ext = if ($item.IsFolder) { "FOLDER" } else { "FILE" } }
                        if (Test-CategoryMatch $ext $category) {
                            Emit-StreamItem -name $name -pPath $pPath -origFolder $origFolder -dateMod $dateDel -size 0 -fmtSize $sizeStr -ext $ext -source "RECYCLE" -layer "Tầng 1 - Thùng rác" -status "Có thể khôi phục về thư mục gốc"
                        }
                    }
                }
            }
        } catch {}
    }

    # Explorer thumbnails belong to the Windows profile on the selected drive.
    if ($depth -eq "QUICK" -and $sourceFilter -in @("ALL", "DISK") -and $env:LOCALAPPDATA.StartsWith($drivePrefix, [StringComparison]::OrdinalIgnoreCase) -and (Test-CategoryMatch "JPG" $category)) {
        Write-Output "STAGE:cache"
        try {
            if (-not $CarveDirectory) { throw "Missing cache directory" }; $outCarveDir = $CarveDirectory
            if (-not (Test-Path $outCarveDir)) { New-Item -ItemType Directory -Path $outCarveDir -Force | Out-Null }
            $explorerDir = "$env:LOCALAPPDATA\Microsoft\Windows\Explorer"
            if (Test-Path $explorerDir) {
                # Scan all thumbcache databases (including thumbcache_exif, 256, 1280, 768, 96, 2560)
                $dbs = Get-ChildItem -Path $explorerDir -Filter "thumbcache_*.db" -ErrorAction SilentlyContinue | Where-Object { $_.Length -gt 50000 }
                foreach ($db in $dbs) {
                    $maxPerDb = if ($db.Name -match "exif") { 200 } elseif ($db.Name -match "256|1280") { 250 } else { 80 }
                    $cFiles = [FastThumbCarver]::CarveDb($db.FullName, $outCarveDir, $maxPerDb)
                    foreach ($cp in $cFiles) {
                        try {
                            $fi = New-Object System.IO.FileInfo($cp)
                            if (Test-CategoryMatch "JPG" $category) {
                                Emit-StreamItem -name $fi.Name -pPath $cp -origFolder "Explorer Cache ($($db.Name))" -dateMod $fi.LastWriteTime.ToString("yyyy-MM-dd HH:mm:ss") -size $fi.Length -fmtSize "" -ext "JPG" -source "CARVE" -layer "Tầng 3 - Bộ nhớ đệm ảnh Windows (Thumbcache)" -status "Phục hồi ảnh từ bộ nhớ đệm Explorer"
                            }
                        } catch {}
                    }
                }
            }
        } catch {}
    }

    # Dấu vết tệp mở gần đây trỏ tới ổ đĩa được chọn.
    if ($sourceFilter -in @("ALL", "DISK")) {
        Write-Output "STAGE:recent"
        try {
            $recentPath = "$env:APPDATA\Microsoft\Windows\Recent"
            if (Test-Path $recentPath) {
                $recents = Get-ChildItem -Path $recentPath -File -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 150
                $sh = New-Object -ComObject WScript.Shell
                foreach ($rf in $recents) {
                    try {
                        $targetPath = ""
                        if ($rf.Extension -eq ".lnk") {
                            $sc = $sh.CreateShortcut($rf.FullName)
                            $targetPath = $sc.TargetPath
                        }
                        if ($targetPath -and $targetPath.StartsWith("${driveLetter}:", [System.StringComparison]::OrdinalIgnoreCase)) {
                            if (Test-Path -LiteralPath $targetPath) { continue }
                            $dispName = [System.IO.Path]::GetFileName($targetPath)
                            if (-not $dispName) { $dispName = $rf.Name.Replace(".lnk", "") }
                            $ext = [System.IO.Path]::GetExtension($dispName).Replace(".", "").ToUpper()
                            if (-not $ext) { $ext = "FILE" }

                            if (Test-CategoryMatch $ext $category) {
                                Emit-StreamItem -name $dispName -pPath $rf.FullName -origFolder ([System.IO.Path]::GetDirectoryName($targetPath)) -dateMod $rf.LastWriteTime.ToString("yyyy-MM-dd HH:mm:ss") -size $rf.Length -fmtSize "" -ext $ext -source "DISK" -layer "Tầng 2 - Dấu vết Recent" -status "Chỉ còn dấu vết lối tắt"
                            }
                        }
                    } catch {}
                }
            }
        } catch {}
    }

    # Quét nhanh bỏ qua nhật ký NTFS; chỉ đọc trong chế độ quét sâu.
    if ($depth -eq "DEEP") {
            Write-Output "STAGE:journal"
            try {
                $journalOutput = & fsutil usn readjournal ${driveLetter}: csv 2>$null | Select-Object -Last 4000
                $systemMetas = @('$MFT', '$LogFile', '$Volume', '$AttrDef', '$Bitmap', '$Boot', '$BadClus', '$Secure', '$UpCase', '$Extend')
                foreach ($line in $journalOutput) {
                    if ($line -match '"(0x[0-9A-Fa-f]+)","([^"]+)","([^"]*)","([^"]*)","([^"]*)"') {
                        $fileName = $Matches[2].Trim()
                        $reason = $Matches[5].Trim()
                        if ($fileName -and ($fileName -notin $systemMetas) -and -not $fileName.StartsWith('~')) {
                            if ($reason -match 'Delete|0x80000200|0x00000200') {
                                $ext = [System.IO.Path]::GetExtension($fileName).Replace('.','').ToUpper()
                                if (-not $ext) { $ext = 'FILE' }
                                if (Test-CategoryMatch $ext $category) {
                                    $isFromRecycle = ($fileName.StartsWith('$R') -or $fileName.StartsWith('$I'))
                                    $layerName = if ($isFromRecycle) { "Tầng 2 - NTFS Journal (Vừa xóa khỏi Thùng rác)" } else { "Tầng 2 - NTFS Journal (Đã xóa)" }
                                    $statusMsg = if ($isFromRecycle) { "Đã xóa vĩnh viễn khỏi Thùng rác (Ghi nhận trong nhật ký NTFS)" } else { "Đã xóa khỏi đĩa (Ghi nhận trong nhật ký NTFS)" }
                                    Emit-StreamItem -name $fileName -pPath "" -origFolder $drivePrefix -dateMod (Get-Date).ToString('yyyy-MM-dd HH:mm:ss') -size 0 -fmtSize "Không rõ" -ext $ext -source "MFT" -layer $layerName -status $statusMsg
                                }
                            }
                        }
                    }
                }
            } catch {}
    }
}

if ($Type -eq "activity") {
    Get-NativeActivity
} elseif ($Type -eq "recyclebin") {
    Get-NativeRecycleBin
} elseif ($Type -eq "restore") {
    Restore-NativeRecycleBinItem -targetPath $TargetPath -targetName $TargetName
} elseif ($Type -eq "deepscan") {
    Get-DeepRecoverableFiles -driveRoot $TargetPath -category $TargetName
} elseif ($Type -eq "unified") {
    Get-UnifiedRecoveryFiles -sourceFilter $SourceFilter -driveRoot $TargetPath -category $TargetName
} elseif ($Type -eq "stream") {
    Stream-RecoveryFiles -sourceFilter $SourceFilter -driveRoot $TargetPath -category $TargetName -depth $ScanDepth
}
