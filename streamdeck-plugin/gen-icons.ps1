# Deploys the branded TFTDeck icons into the plugin.
# Source of truth: branding\icons (real PNGs at 1x and @2x). This copies them into
# com.yourname.tftdeck.sdPlugin\icons so a build never overwrites the branding with
# placeholders. Re-run any time after updating branding\icons.
# (ASCII only: Windows PowerShell 5.1 mis-parses non-ASCII chars in -File scripts.)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Definition
$srcDir = Join-Path $root "branding\icons"
$outDir = Join-Path $root "com.yourname.tftdeck.sdPlugin\icons"
New-Item -ItemType Directory -Force -Path $outDir | Out-Null

if (-not (Test-Path $srcDir)) {
    Write-Host "WARNING: branding icons folder not found; leaving existing icons untouched."
    return
}

Copy-Item (Join-Path $srcDir "*.png") $outDir -Force
Write-Host "Branded icons copied to $outDir"

# Also deploy the on-key background art (slot/macro/stat backgrounds) into bg\.
# The plugin loads these at runtime from <plugin>\bg\<name>.png.
$bgSrc = Join-Path $root "branding\bg"
$bgOut = Join-Path $root "com.yourname.tftdeck.sdPlugin\bg"
if (Test-Path $bgSrc) {
    New-Item -ItemType Directory -Force -Path $bgOut | Out-Null
    Copy-Item (Join-Path $bgSrc "*.png") $bgOut -Force
    Write-Host "Background art copied to $bgOut"
}
Get-ChildItem $outDir | Select-Object Name, Length | Format-Table -AutoSize
