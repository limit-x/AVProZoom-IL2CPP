# AVProZoomIL2CPP 构建脚本（Windows；需要 .NET SDK 8 与已安装并运行过一次的 BepInEx 6 IL2CPP）
# 来源：limit-x | https://github.com/limit-x/AVProZoom-IL2CPP
param(
    [Parameter(Position = 0)]
    [string]$GameDir = ''
)

$ErrorActionPreference = 'Stop'

. (Join-Path $PSScriptRoot 'common.ps1')

$Root = Split-Path -Parent $PSScriptRoot

try {
    $dir = Resolve-GameDirInteractive $GameDir $Root
    if (-not (Test-GameRoot $dir)) {
        throw "目录不是受支持的《番外篇》IL2CPP 游戏目录：$dir"
    }
    $dataDir = Get-GameDataDir $dir
    $bep = Join-Path $dir 'BepInEx'
    $interopMarker = Join-Path $bep 'interop\AVProVideo.Extensions.UnityUI.dll'
    if (-not (Test-Path -LiteralPath (Join-Path $bep 'core\BepInEx.Unity.IL2CPP.dll') -PathType Leaf)) {
        throw '未找到 BepInEx 6 IL2CPP：请先运行 install.bat，并启动游戏一次让 BepInEx 生成 interop 程序集。'
    }
    if (-not (Test-Path -LiteralPath $interopMarker -PathType Leaf)) {
        throw '未找到 BepInEx\interop：请先启动游戏一次，等待 BepInEx 6 生成 IL2CPP interop 程序集后再构建。'
    }
    Write-Host ("游戏目录：" + $dir)
    Write-Host ("引用目录（BepInEx core + interop）：" + $bep)

    $dist = Join-Path $Root 'dist'
    New-Item -ItemType Directory -Path $dist -Force | Out-Null
    $proj = Join-Path $Root 'src\AVProZoomIL2CPP.csproj'

    Write-Host '正在编译（dotnet build，net6.0）...'
    & dotnet build $proj -c Release -o $dist "-p:RefsDir=$bep" --nologo -v minimal
    if ($LASTEXITCODE -ne 0) { throw ("dotnet build 失败，退出码 " + $LASTEXITCODE) }

    foreach ($extra in @('AVProZoomIL2CPP.deps.json', 'AVProZoomIL2CPP.pdb', 'AVProZoomIL2CPP.xml')) {
        $p = Join-Path $dist $extra
        if (Test-Path -LiteralPath $p -PathType Leaf) { Remove-Item -LiteralPath $p -Force }
    }

    $dll = Join-Path $dist 'AVProZoomIL2CPP.dll'
    if (-not (Test-DllWatermark $dll)) { throw '构建产物缺失或未包含水印字符串。' }
    $hash = (Get-FileHash -LiteralPath $dll -Algorithm SHA256).Hash.ToLowerInvariant()
    $size = (Get-Item -LiteralPath $dll).Length
    Write-Host ''
    Write-Host ("构建成功：" + $dll)
    Write-Host ("大小：" + $size + " 字节 | SHA256：" + $hash)
    exit 0
} catch {
    Write-Host ''
    Write-Host ("错误：" + $_.Exception.Message) -ForegroundColor Red
    exit 1
}
