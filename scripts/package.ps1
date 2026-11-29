# Assemble a distributable CuRmlGUI plugin folder and zip it.
#   powershell -ExecutionPolicy Bypass -File scripts\package.ps1 [-Config Release]
# Expects bin\<Config>\CuRmlGUI.dll and native\out\<Config>\WebGUINative.dll to exist.
# NOTE: keep this file ASCII-only. Windows PowerShell 5.1 reads .ps1 as the ANSI
# codepage (GBK) unless a UTF-8 BOM is present, so any non-ASCII comment can
# mis-decode and swallow the next line (a real bug we hit with the shader block).
param(
    [ValidateSet("Debug", "Release")]
    [string]$Config = "Release",
    [string]$OutDir = "publish"
)

$ErrorActionPreference = "Stop"
$root  = Split-Path -Parent $PSScriptRoot
$bin   = Join-Path $root "bin\$Config"
$native = Join-Path $root "native\out\$Config\WebGUINative.dll"

# Version read from csproj (CuRmlGUI-<Version>.zip), so it stays in sync with
# CuRmlGuiPlugin.Version and the csproj.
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

# Liquid-glass dispersion shader (Unity-editor precompiled AssetBundle; runtime
# Shader.CreateShader is unavailable). Same source as deploy.ps1, otherwise the
# release zip misses it and consumer LiquidGlass dispersion silently no-ops.
$shaderSrc = Join-Path $root "native\out\shaders\curaglglass"
if (Test-Path $shaderSrc) {
    $shaderDst = Join-Path $stage "assets\shaders"
    New-Item -ItemType Directory -Force -Path $shaderDst | Out-Null
    Copy-Item $shaderSrc (Join-Path $shaderDst "curaglglass") -Force
}

# LICENSE: MIT attribution requires it and the size is negligible, so keep it.
# README and the CuUiSkin consumer demo are deliberately EXCLUDED: the release
# zip ships only runtime files; usage docs live in the repo (AGENTS.md: release
# package is DLL-only, no README).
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
