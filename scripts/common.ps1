# AVProZoomIL2CPP 安装/构建脚本共用函数（Windows PowerShell 5.1 兼容）
# 来源：limit-x | https://github.com/limit-x/AVProZoom-IL2CPP

$script:GameFolderName = '你好！我们还有场恋爱没谈-番外篇'

function Get-GameDataDir {
    param([string]$Dir)
    if ([string]::IsNullOrWhiteSpace($Dir)) { return '' }
    if (-not (Test-Path -LiteralPath $Dir -PathType Container)) { return '' }
    if (-not (Test-Path -LiteralPath (Join-Path $Dir 'GameAssembly.dll') -PathType Leaf)) { return '' }
    $children = @(Get-ChildItem -LiteralPath $Dir -Directory -ErrorAction SilentlyContinue | Where-Object { $_.Name -like '*_Data' })
    foreach ($c in $children) {
        $meta = Join-Path $c.FullName 'il2cpp_data\Metadata\global-metadata.dat'
        $avpro = Join-Path $c.FullName 'Plugins\x86_64\AVProVideo.dll'
        if ((Test-Path -LiteralPath $meta -PathType Leaf) -and (Test-Path -LiteralPath $avpro -PathType Leaf)) {
            return $c.FullName
        }
    }
    return ''
}

function Test-GameRoot {
    param([string]$Dir)
    return -not [string]::IsNullOrEmpty((Get-GameDataDir $Dir))
}

function Normalize-GameDir {
    param([string]$Dir)
    if ($null -eq $Dir) { return '' }
    $Dir = $Dir.Trim().Trim('"').Trim("'")
    if ([string]::IsNullOrWhiteSpace($Dir)) { return '' }
    if (-not (Test-Path -LiteralPath $Dir)) { return $Dir }
    $item = Get-Item -LiteralPath $Dir -ErrorAction SilentlyContinue
    if ($null -ne $item) {
        if (-not $item.PSIsContainer) {
            $Dir = Split-Path -Parent $item.FullName
        } else {
            $Dir = $item.FullName
        }
    }
    $leaf = Split-Path -Leaf $Dir
    if ($leaf -like '*_Data') {
        $Dir = Split-Path -Parent $Dir
    }
    return $Dir
}

function Get-SteamLibraries {
    $libs = New-Object System.Collections.Generic.List[string]
    $steam = ''
    try {
        $steam = (Get-ItemProperty -LiteralPath 'HKCU:\Software\Valve\Steam' -ErrorAction Stop).SteamPath
    } catch { }
    if ([string]::IsNullOrWhiteSpace($steam)) {
        try {
            $steam = (Get-ItemProperty -LiteralPath 'HKLM:\SOFTWARE\WOW6432Node\Valve\Steam' -ErrorAction Stop).InstallPath
        } catch { }
    }
    if ([string]::IsNullOrWhiteSpace($steam)) {
        foreach ($p in @('C:\Program Files (x86)\Steam', 'C:\Program Files\Steam', 'D:\Steam', 'E:\Steam', 'F:\Steam')) {
            if (Test-Path -LiteralPath $p -PathType Container) { $steam = $p; break }
        }
    }
    if ([string]::IsNullOrWhiteSpace($steam)) { return $libs }

    $steam = $steam -replace '/', '\'
    if (-not ($libs -contains $steam)) { $libs.Add($steam) }

    $vdf = Join-Path $steam 'steamapps\libraryfolders.vdf'
    if (Test-Path -LiteralPath $vdf -PathType Leaf) {
        try {
            $text = Get-Content -LiteralPath $vdf -Raw -Encoding UTF8
            $patterns = @('"path"\s+"([^"]+)"', '^\s*"\d+"\s+"([^"]+)"')
            foreach ($pat in $patterns) {
                foreach ($m in [regex]::Matches($text, $pat, [System.Text.RegularExpressions.RegexOptions]::Multiline)) {
                    $p = $m.Groups[1].Value -replace '\\\\', '\'
                    if (-not [string]::IsNullOrWhiteSpace($p) -and -not ($libs -contains $p)) {
                        $libs.Add($p)
                    }
                }
            }
        } catch { }
    }
    return $libs
}

function Get-EpicManifestEntries {
    # 读取 Epic Games Launcher 清单（旧版 / 新版 / 桌面端导入扫描）以及默认安装目录
    $entries = New-Object System.Collections.Generic.List[object]
    $manifestDirs = New-Object System.Collections.Generic.List[string]
    try {
        if (-not [string]::IsNullOrWhiteSpace($env:ProgramData)) {
            $manifestDirs.Add((Join-Path $env:ProgramData 'Epic\EpicGamesLauncher\Data\Manifests'))
        }
        if (-not [string]::IsNullOrWhiteSpace($env:LOCALAPPDATA)) {
            $manifestDirs.Add((Join-Path $env:LOCALAPPDATA 'EpicGamesLauncher\Saved\Manifests'))
            $manifestDirs.Add((Join-Path $env:LOCALAPPDATA 'com.epicgames.eglv2\import-scan\v1-items'))
        }
    } catch { }
    foreach ($md in $manifestDirs) {
        if (-not (Test-Path -LiteralPath $md -PathType Container)) { continue }
        foreach ($f in @(Get-ChildItem -LiteralPath $md -Filter '*.item' -File -ErrorAction SilentlyContinue)) {
            try {
                $j = Get-Content -LiteralPath $f.FullName -Raw -Encoding UTF8 | ConvertFrom-Json
                $loc = ''
                foreach ($prop in @('InstallLocation', 'installLocation', 'install_location')) {
                    $v = $j.$prop
                    if (-not [string]::IsNullOrWhiteSpace([string]$v)) { $loc = [string]$v; break }
                }
                if ([string]::IsNullOrWhiteSpace($loc)) { continue }
                $title = ''
                foreach ($tp in @('DisplayName', 'AppName', 'CatalogItemId')) {
                    if (-not [string]::IsNullOrWhiteSpace([string]$j.$tp)) { $title = $title + ' ' + [string]$j.$tp }
                }
                $entries.Add([pscustomobject]@{ Location = $loc; Title = $title })
            } catch { }
        }
    }
    foreach ($p in @('C:\Program Files\Epic Games', 'C:\Program Files (x86)\Epic Games')) {
        if (-not (Test-Path -LiteralPath $p -PathType Container)) { continue }
        foreach ($d in @(Get-ChildItem -LiteralPath $p -Directory -ErrorAction SilentlyContinue)) {
            $entries.Add([pscustomobject]@{ Location = $d.FullName; Title = $d.Name })
        }
    }
    return $entries
}

function Get-GameCandidates {
    param([string]$Explicit)
    $result = New-Object System.Collections.Generic.List[string]
    $seen = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)

    if (-not [string]::IsNullOrWhiteSpace($Explicit)) {
        $dir = Normalize-GameDir $Explicit
        if (-not [string]::IsNullOrWhiteSpace($dir) -and $seen.Add($dir)) { $result.Add($dir) }
        return $result
    }

    foreach ($lib in (Get-SteamLibraries)) {
        $common = Join-Path $lib 'steamapps\common'
        if (-not (Test-Path -LiteralPath $common -PathType Container)) { continue }
        $exact = Join-Path $common $script:GameFolderName
        if (Test-Path -LiteralPath $exact -PathType Container) {
            $n = Normalize-GameDir $exact
            if ($seen.Add($n)) { $result.Add($n) }
        }
        foreach ($d in @(Get-ChildItem -LiteralPath $common -Directory -ErrorAction SilentlyContinue)) {
            if ($d.Name -eq $script:GameFolderName) { continue }
            if ($d.Name -like '*番外*') {
                $n = Normalize-GameDir $d.FullName
                if ($seen.Add($n)) { $result.Add($n) }
            }
        }
    }

    # Epic Games（Epic Games Launcher 清单 + 默认安装目录）
    foreach ($item in @(Get-EpicManifestEntries)) {
        $loc = [string]$item.Location
        $n = Normalize-GameDir $loc
        if ([string]::IsNullOrWhiteSpace($n)) { continue }
        if (-not (Test-Path -LiteralPath $n -PathType Container)) { continue }
        $leaf = Split-Path -Leaf $n
        $label = $leaf + ' ' + [string]$item.Title
        $isTarget = ($leaf -eq $script:GameFolderName) -or ($label -like '*番外*') -or ($label -like '*你好*恋爱没谈*') -or ($label -like '*Hello*Love*')
        if (-not $isTarget) { continue }
        if (-not (Test-GameRoot $n)) { continue }
        if ($seen.Add($n)) { $result.Add($n) }
    }
    return $result
}

function Get-GameProcesses {
    param([string]$GameDir)
    $hits = New-Object System.Collections.Generic.List[string]
    if ([string]::IsNullOrWhiteSpace($GameDir)) { return $hits }
    $full = $GameDir
    try { $full = (Get-Item -LiteralPath $GameDir).FullName } catch { }
    $prefix = $full.TrimEnd('\') + '\'
    foreach ($p in @(Get-Process -ErrorAction SilentlyContinue)) {
        try {
            $path = $p.Path
            if (-not [string]::IsNullOrWhiteSpace($path) -and $path.StartsWith($prefix, [System.StringComparison]::OrdinalIgnoreCase)) {
                $hits.Add($p.ProcessName + ' (PID ' + $p.Id + ')')
            }
        } catch { }
    }
    return $hits
}

function Test-DllWatermark {
    param([string]$DllPath)
    if (-not (Test-Path -LiteralPath $DllPath -PathType Leaf)) { return $false }
    $bytes = [System.IO.File]::ReadAllBytes($DllPath)
    $ascii = [System.Text.Encoding]::ASCII.GetString($bytes)
    $flat = $ascii.Replace([string][char]0, '')
    $utf16a = [System.Text.Encoding]::Unicode.GetString($bytes)
    $utf16b = ''
    if ($bytes.Length -gt 1) { $utf16b = [System.Text.Encoding]::Unicode.GetString($bytes, 1, $bytes.Length - 1) }
    foreach ($marker in @('limit-x', 'github.com/limit-x/AVProZoom-IL2CPP', 'avprozoom-il2cpp-2026')) {
        if (($ascii.IndexOf($marker, [System.StringComparison]::Ordinal) -lt 0) -and
            ($flat.IndexOf($marker, [System.StringComparison]::Ordinal) -lt 0) -and
            ($utf16a.IndexOf($marker, [System.StringComparison]::Ordinal) -lt 0) -and
            ($utf16b.IndexOf($marker, [System.StringComparison]::Ordinal) -lt 0)) {
            return $false
        }
    }
    return $true
}

function Set-BepInExIniValue {
    param([string]$GameDir, [string]$Section, [string]$Key, [string]$Value)
    $cfgDir = Join-Path $GameDir 'BepInEx\config'
    $cfgPath = Join-Path $cfgDir 'BepInEx.cfg'
    New-Item -ItemType Directory -Path $cfgDir -Force | Out-Null
    $entry = $Key + ' = ' + $Value
    if (-not (Test-Path -LiteralPath $cfgPath -PathType Leaf)) {
        [System.IO.File]::WriteAllText($cfgPath, "[" + $Section + "]`n" + $entry + "`n", (New-Object System.Text.UTF8Encoding($false)))
        return $true
    }
    $lines = New-Object System.Collections.Generic.List[string]
    foreach ($l in [System.IO.File]::ReadAllLines($cfgPath)) { $lines.Add($l) }
    $sec = ''
    $secHeader = -1
    $keyLine = -1
    for ($i = 0; $i -lt $lines.Count; $i++) {
        $t = $lines[$i].Trim()
        if ($t -match '^\[(.+)\]$') {
            $sec = $Matches[1]
            if ($sec -ieq $Section -and $secHeader -lt 0) { $secHeader = $i }
        } elseif ($sec -ieq $Section -and $t -match ('^' + [regex]::Escape($Key) + '\s*=')) {
            $keyLine = $i
        }
    }
    $changed = $false
    if ($keyLine -ge 0) {
        if ($lines[$keyLine].Trim() -ne $entry) {
            $lines[$keyLine] = $entry
            $changed = $true
        }
    } elseif ($secHeader -ge 0) {
        $lines.Insert($secHeader + 1, $entry)
        $changed = $true
    } else {
        $lines.Add('[' + $Section + ']')
        $lines.Add($entry)
        $changed = $true
    }
    if ($changed) {
        [System.IO.File]::WriteAllLines($cfgPath, $lines.ToArray(), (New-Object System.Text.UTF8Encoding($false)))
    }
    return $changed
}

function Set-BepInExUnityLogOff {
    param([string]$GameDir)
    return Set-BepInExIniValue $GameDir 'Logging' 'UnityLogListening' 'false'
}

function Set-BepInExConsoleOff {
    param([string]$GameDir)
    return Set-BepInExIniValue $GameDir 'Logging.Console' 'Enabled' 'false'
}

function Resolve-GameDirInteractive {
    param([string]$Explicit, [string]$Root)
    $candidates = @(Get-GameCandidates $Explicit)
    if ($candidates.Count -eq 1) { return $candidates[0] }

    if ($candidates.Count -gt 1) {
        Write-Host '找到多个可能的游戏目录：'
        for ($i = 0; $i -lt $candidates.Count; $i++) {
            Write-Host ("  [{0}] {1}" -f ($i + 1), $candidates[$i])
        }
        $pick = Read-Host '请输入编号（直接回车取消）'
        $idx = 0
        if ([int]::TryParse($pick, [ref]$idx) -and $idx -ge 1 -and $idx -le $candidates.Count) {
            return $candidates[$idx - 1]
        }
        throw '已取消。'
    }

    Write-Host ''
    Write-Host '没有自动找到游戏目录。'
    Write-Host "请把《你好！我们还有场恋爱没谈-番外篇》根目录（包含 GameAssembly.dll 和 *_Data 文件夹）拖进本窗口，或粘贴路径后回车："
    for ($try = 0; $try -lt 5; $try++) {
        $input = Read-Host '游戏目录'
        $dir = Normalize-GameDir $input
        if ([string]::IsNullOrWhiteSpace($dir)) { continue }
        if (Test-GameRoot $dir) { return $dir }
        Write-Host '该目录未通过校验（需要根目录有 GameAssembly.dll，且 *_Data\il2cpp_data\Metadata\global-metadata.dat 与 *_Data\Plugins\x86_64\AVProVideo.dll 存在）。'
    }
    throw '未选择有效的游戏目录。'
}
