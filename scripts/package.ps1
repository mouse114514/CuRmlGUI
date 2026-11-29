# Assemble a distributable CuRmlGUI plugin folder and zip it.
#   powershell -ExecutionPolicy Bypass -File scripts\package.ps1 [-Config Release]
# Expects bin\<Config>\CuRmlGUI.dll and native\out\<Config>\WebGUINative.dll to exist.
param(
    [ValidateSet("Debug", "Release")]
    [string]$Config = "Release",
    [string]$OutDir = "publish"
)

$ErrorActionPreference = "Stop"
$root  = Split-Path -Parent $PSScriptRoot
$bin   = Join-Path $root "bin\$Config"
$native = Join-Path $root "native\out\$Config\WebGUINative.dll"

# 版本从 csproj 读（CuRmlGUI-<Version>.zip），避免与 CuRmlGuiPlugin.Version / csproj 脱节。
$ver = "0.0.0"
$verMatch = Select-String -Path (Join-Path $root "CuRmlGUI.csproj") -Pattern '<Version>(.*?)</Version>'
if ($verMatch) { $ver = $verMatch.Matches[0].Groups[1].Value.Trim() }
if ([string]::IsNullOrWhiteSpace($ver)) { $ver = "0.0.0" }

$managed = Join-Path $bin "CuRmlGUI.dll"
if (-not (Test-Path $managed)) { throw "Missing $managed. Build managed first." }
if (-not (Test-Path $native))  { throw "Missing $native. Build native first." }

$stage = Join-Path $root "$OutDir\CuRmlGUI"
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory -Force -Path $stage | Out-Null

# Managed plugin + deps
Copy-Item $managed (Join-Path $stage "CuRmlGUI.dll") -Force
foreach ($dep in @("SkiaSharp.dll", "libSkiaSharp.dll",
                   "System.Buffers.dll", "System.Memory.dll",
                   "System.Numerics.Vectors.dll", "System.Runtime.CompilerServices.Unsafe.dll")) {
    $p = Join-Path $bin $dep
    if (Test-Path $p) { Copy-Item $p (Join-Path $stage $dep) -Force }
}

# Native runtime
Copy-Item $native (Join-Path $stage "WebGUINative.dll") -Force

# Fonts
$fontsSrc = Join-Path $root "assets\fonts"
$fontsDst = Join-Path $stage "assets\fonts"
New-Item -ItemType Directory -Force -Path $fontsDst | Out-Null
Copy-Item (Join-Path $fontsSrc "*") $fontsDst -Force

# 液态玻璃色散 shader（Unity 编辑器预编译 AssetBundle，运行时 Shader.CreateShader 不可用；
# 与 deploy.ps1 保持同一来源，否则发行包缺它 → 消费端 LiquidGlass 色散不生效）。
$shaderSrc = Join-Path $root "native\out\shaders\curaglglass"
if (Test-Path $shaderSrc) {
    $shaderDst = Join-Path $stage "assets\shaders"
    New-Item -ItemType Directory -Force -Path $shaderDst | Out-Null
    Copy-Item $shaderSrc (Join-Path $shaderDst "curaglglass") -Force
}

# LICENSE：MIT 归属要求保留，且体积可忽略，随包带上。
# 说明：README / 消费端示例（CuUiSkin）刻意**不带** —— 发行包只放运行时文件，
# 库模组的用法说明在仓库里，不重复塞进 zip（AGENTS.md：发行包只放 DLL，不需要 README）。
$license = Join-Path $root "LICENSE"
if (Test-Path $license) { Copy-Item $license (Join-Path $stage "LICENSE") -Force }

# Zip
$zip = Join-Path $root "$OutDir\CuRmlGUI-$ver.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path $stage -DestinationPath $zip -CompressionLevel Optimal

Write-Host "== Packaged =="
Get-ChildItem $stage -Recurse -File | ForEach-Object {
    "{0,12}  {1}" -f $_.Length, $_.FullName.Substring($stage.Length + 1)
}
Write-Host "== Zip =="
Write-Host $zip
