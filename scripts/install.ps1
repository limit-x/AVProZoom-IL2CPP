# AVProZoomIL2CPP 安装 / 卸载脚本（Windows PowerShell 5.1 兼容）
# 来源：limit-x | https://github.com/limit-x/AVProZoom-IL2CPP​‌‌​‌‌​​​‌‌​‌​​‌​‌‌​‌‌​‌​‌‌​‌​​‌​‌‌‌​‌​​​​‌​‌‌​‌​‌‌‌‌​​​
# 不会修改或删除任何游戏原始文件；只额外添加 BepInEx 6 (IL2CPP) 与插件文件。
param(
    [Parameter(Position = 0)]
    [string]$GameDir = '',
    [switch]$Uninstall
)

$ErrorActionPreference = 'Stop'

. (Join-Path $PSScriptRoot 'common.ps1')

$Root = Split-Path -Parent $PSScriptRoot
$ModVersion = '1.0.0'
$BepInExZipName = 'BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.738+af0cba7.zip'
$BepInExZipSha256 = 'fad35df35209ff667512962bbf7874495ba124e4c1b5cd12096fc09b5b9b34b3'
$UnityLibsZipName = '2022.3.53.zip'
$UnityLibsZipSha256 = 'baef94833f1bc9df07989b5b39740ece8a53aa3c49afd386c46e09565b37871d'
$DllSource = Join-Path $Root 'dist\AVProZoomIL2CPP.dll'

try {
    $dir = Resolve-GameDirInteractive $GameDir $Root
    if (-not (Test-GameRoot $dir)) {
        throw "目录不是受支持的《番外篇》IL2CPP 游戏目录：$dir"
    }
    $item = Get-Item -LiteralPath $dir
    $dir = $item.FullName

    $running = @(Get-GameProcesses $dir)
    if ($running.Count -gt 0) {
        throw ("游戏正在运行，请先完全退出游戏再操作：" + ($running -join ', '))
    }

    $bepCore = Join-Path $dir 'BepInEx\core\BepInEx.Unity.IL2CPP.dll'
    $pluginsRoot = Join-Path $dir 'BepInEx\plugins'
    $plugDir = Join-Path $pluginsRoot 'AVProZoomIL2CPP'
    $manifestPath = Join-Path $plugDir 'install_manifest.txt'

    if ($Uninstall) {
        Write-Host "== 卸载 AVProZoomIL2CPP =="
        Write-Host ("游戏目录：" + $dir)

        $installedByMod = $false
        if (Test-Path -LiteralPath $manifestPath -PathType Leaf) {
            foreach ($line in @(Get-Content -LiteralPath $manifestPath -Encoding UTF8)) {
                if ($line -match '^bepinex_installed_by_mod=(.+)$') {
                    $installedByMod = ($Matches[1].Trim() -ieq 'True')
                }
            }
        }

        if (Test-Path -LiteralPath $plugDir) {
            Remove-Item -LiteralPath $plugDir -Recurse -Force
            Write-Host ("已移除插件目录：" + $plugDir)
        } else {
            Write-Host '未找到 AVProZoomIL2CPP 插件目录（可能已卸载）。'
        }

        $cfg = Join-Path $dir 'BepInEx\config\com.limit-x.avprozoom.il2cpp.cfg'
        if (Test-Path -LiteralPath $cfg -PathType Leaf) {
            Remove-Item -LiteralPath $cfg -Force
            Write-Host '已移除插件配置文件。'
        }

        if ($installedByMod) {
            $remaining = @()
            if (Test-Path -LiteralPath $pluginsRoot) {
                $remaining = @(Get-ChildItem -LiteralPath $pluginsRoot -Force -ErrorAction SilentlyContinue)
            }
            $patchersRoot = Join-Path $dir 'BepInEx\patchers'
            $remainingPatchers = @()
            if (Test-Path -LiteralPath $patchersRoot) {
                $remainingPatchers = @(Get-ChildItem -LiteralPath $patchersRoot -Force -ErrorAction SilentlyContinue)
            }
            if ($remaining.Count -eq 0 -and $remainingPatchers.Count -eq 0) {
                foreach ($f in @('winhttp.dll', 'doorstop_config.ini', '.doorstop_version', 'changelog.txt')) {
                    $p = Join-Path $dir $f
                    if (Test-Path -LiteralPath $p -PathType Leaf) { Remove-Item -LiteralPath $p -Force }
                }
                $bepDir = Join-Path $dir 'BepInEx'
                if (Test-Path -LiteralPath $bepDir) { Remove-Item -LiteralPath $bepDir -Recurse -Force }
                $dotnetDir = Join-Path $dir 'dotnet'
                if (Test-Path -LiteralPath $dotnetDir) { Remove-Item -LiteralPath $dotnetDir -Recurse -Force }
                Write-Host '已移除随本 Mod 安装的 BepInEx 6 (IL2CPP) 加载器（未改动任何游戏原文件）。'
            } else {
                Write-Host '检测到 BepInEx 中还有其他插件/补丁，已保留 BepInEx 加载器，仅移除 AVProZoomIL2CPP。'
            }
        } else {
            Write-Host 'BepInEx 不是本 Mod 安装的（或不确定来源），已保留加载器。'
        }
        Write-Host '卸载完成。'
        exit 0
    }

    # ---------- 安装 ----------
    Write-Host "== 安装 AVProZoomIL2CPP v$ModVersion =="
    Write-Host ("游戏目录：" + $dir)

    if (-not (Test-DllWatermark $DllSource)) {
        throw "dist\AVProZoomIL2CPP.dll 缺失或未通过水印校验（可能不是官方构建）。"
    }

    $loaderPresent = Test-Path -LiteralPath $bepCore -PathType Leaf
    $strayLoader = (Test-Path -LiteralPath (Join-Path $dir 'winhttp.dll')) -or (Test-Path -LiteralPath (Join-Path $dir 'doorstop_config.ini'))
    if (-not $loaderPresent -and $strayLoader) {
        throw '游戏目录里已有非 BepInEx 6 的 winhttp.dll / doorstop_config.ini，为避免破坏原内容已中止。'
    }

    $installedByMod = $false
    if (Test-Path -LiteralPath $manifestPath -PathType Leaf) {
        foreach ($line in @(Get-Content -LiteralPath $manifestPath -Encoding UTF8)) {
            if ($line -match '^bepinex_installed_by_mod=(.+)$') {
                $installedByMod = ($Matches[1].Trim() -ieq 'True')
            }
        }
    }
    if (-not $loaderPresent) {
        $zip = Join-Path $Root ('third_party\' + $BepInExZipName)
        if (-not (Test-Path -LiteralPath $zip -PathType Leaf)) {
            throw ("缺少 BepInEx 压缩包：" + $zip)
        }
        $sha = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()
        if ($sha -ne $BepInExZipSha256) {
            throw ("BepInEx 压缩包 SHA256 校验失败：" + $sha)
        }
        Expand-Archive -LiteralPath $zip -DestinationPath $dir -Force
        if (-not (Test-Path -LiteralPath $bepCore -PathType Leaf)) {
            throw 'BepInEx 解压后未找到 BepInEx\core\BepInEx.Unity.IL2CPP.dll'
        }
        $installedByMod = $true
        Write-Host '已安装 BepInEx 6.0.0-be.738 (IL2CPP win-x64) 加载器（新增文件，不覆盖原游戏文件）。'
    } else {
        Write-Host '检测到已安装 BepInEx 6 IL2CPP：保留现有加载器，只安装 AVProZoomIL2CPP 插件。'
    }

    # 预置 BepInEx 6 生成 interop 所需的 Unity 基础库，避免首次启动必须联网下载
    try {
        $unityLibsDir = Join-Path $dir 'BepInEx\unity-libs'
        $unityLibsDst = Join-Path $unityLibsDir $UnityLibsZipName
        if (-not (Test-Path -LiteralPath $unityLibsDst -PathType Leaf)) {
            $unityLibsSrc = Join-Path $Root ('third_party\' + $UnityLibsZipName)
            if (-not (Test-Path -LiteralPath $unityLibsSrc -PathType Leaf)) {
                throw ("缺少 Unity 基础库压缩包：" + $unityLibsSrc)
            }
            $ulSha = (Get-FileHash -LiteralPath $unityLibsSrc -Algorithm SHA256).Hash.ToLowerInvariant()
            if ($ulSha -ne $UnityLibsZipSha256) {
                throw ("Unity 基础库压缩包 SHA256 校验失败：" + $ulSha)
            }
            New-Item -ItemType Directory -Path $unityLibsDir -Force | Out-Null
            Copy-Item -LiteralPath $unityLibsSrc -Destination $unityLibsDst -Force
            Write-Host '已预置 Unity 基础库（BepInEx\unity-libs\2022.3.53.zip），首次启动生成 interop 无需联网下载。'
        }
    } catch {
        throw ('无法准备 BepInEx unity-libs：' + $_.Exception.Message)
    }

    # 本作在 Unity 2022.3.53f1c1 (IL2CPP) 上会在 BepInEx 挂钩 Unity 日志时于 Il2CppInterop 内崩溃，必须关闭。
    try {
        $cfgChanged = Set-BepInExUnityLogOff $dir
        if ($cfgChanged) {
            Write-Host '已设置 BepInEx.cfg：UnityLogListening = false（本游戏必需，否则启动时 Il2CppInterop 崩溃）。'
        } else {
            Write-Host 'BepInEx.cfg：UnityLogListening 已是 false。'
        }
    } catch {
        throw ('无法写入 BepInEx.cfg（UnityLogListening = false）：' + $_.Exception.Message)
    }

    # 关闭 BepInEx 6 的控制台窗口（否则启动时会弹出一个黑色控制台窗口，中文标题/输出在部分系统上还是乱码）
    try {
        $consoleChanged = Set-BepInExConsoleOff $dir
        if ($consoleChanged) {
            Write-Host '已设置 BepInEx.cfg：Logging.Console.Enabled = false（不弹出 BepInEx 控制台窗口，日志仍写入文件）。'
        } else {
            Write-Host 'BepInEx.cfg：Logging.Console.Enabled 已是 false。'
        }
    } catch {
        throw ('无法写入 BepInEx.cfg（Logging.Console.Enabled = false）：' + $_.Exception.Message)
    }

    New-Item -ItemType Directory -Path $plugDir -Force | Out-Null
    Copy-Item -LiteralPath $DllSource -Destination (Join-Path $plugDir 'AVProZoomIL2CPP.dll') -Force
    $manifest = "mod=AVProZoomIL2CPP`nversion=$ModVersion`nbepinex_installed_by_mod=$installedByMod`ninstalled_utc=$([DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ssZ'))`ngame_dir=$dir`n"
    [System.IO.File]::WriteAllText($manifestPath, $manifest, (New-Object System.Text.UTF8Encoding($false)))

    Write-Host ''
    Write-Host '安装完成。'
    Write-Host ("插件：" + (Join-Path $plugDir 'AVProZoomIL2CPP.dll'))
    Write-Host ("配置文件（首次启动游戏后生成）：" + (Join-Path $dir 'BepInEx\config\com.limit-x.avprozoom.il2cpp.cfg'))
    Write-Host ("详细日志：" + (Join-Path $dir 'BepInEx\LogOutput.log'))
    Write-Host ("Mod 日志：" + (Join-Path $env:LOCALAPPDATA 'AVProZoomIL2CPP\zoom.log'))
    Write-Host ''
    Write-Host '注意：首次启动时 BepInEx 6 会自动生成 IL2CPP interop 程序集，可能需要等待约 10–30 秒，属正常现象。'
    Write-Host '使用方法：播放视频后滚轮放大/缩小（以鼠标位置为锚点），放大后按住左键拖动平移（不会呼出控制栏），右键恢复 1x。'
    Write-Host '卸载方法：运行 uninstall.bat（或 install.bat -Uninstall）。'
    exit 0
} catch {
    Write-Host ''
    Write-Host ("错误：" + $_.Exception.Message) -ForegroundColor Red
    exit 1
}
