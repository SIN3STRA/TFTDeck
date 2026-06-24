# ===========================================================================
# Generates TFT_Full_Control_XL.streamDeckProfile for a Stream Deck XL (8x4),
# using the SAME action UUIDs the plugin's manifest.json declares so the
# CLICK/CALIBRATE keys resolve to real actions on import.
#
# Package layout (a .streamDeckProfile is a ZIP):
#   package.json
#   Profiles/<profileUUID>.sdProfile/manifest.json          (top manifest, Pages.Pages)
#   Profiles/<profileUUID>.sdProfile/Profiles/<pageUUID>/manifest.json  (one per page)
# ===========================================================================
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Definition

# ---- Action UUIDs: MUST match com.yourname.tftdeck.sdPlugin/manifest.json ----
$UUID_CLICK     = "com.yourname.tftdeck.click"
$UUID_CALIBRATE = "com.yourname.tftdeck.calibrate"
$UUID_SELECTOR  = "com.yourname.tftdeck.setselector"
$UUID_HOTKEY    = "com.elgato.streamdeck.system.hotkey"
$PLUGIN_UUID    = "com.yourname.tftdeck"

function New-Uuid { [guid]::NewGuid().ToString("N").ToUpper() }

# ---- Action builders -------------------------------------------------------

function State($title, $align) {
    return [ordered]@{
        Image          = ""
        Title          = $title
        TitleAlignment = $align
        ShowTitle      = $true
        FFamily        = ""
        FSize          = "10"
        FStyle         = ""
        FUnderline     = $false
        TitleColor     = "#ffffff"
    }
}

# Native Elgato hotkey. NativeCode/QTKeyCode are set equal to the Windows virtual
# key code; that is correct for letters/digits/space. (PrintScreen etc. may need a
# one-time re-press of the binding in the Stream Deck UI -- see README.)
function HotkeyAction($name, $ctrl, $alt, $shift, $vk) {
    return [ordered]@{
        Name     = $name
        Settings = [ordered]@{
            Hotkeys = @(
                [ordered]@{
                    KeyCmd     = $false
                    KeyCtrl    = [bool]$ctrl
                    KeyOption  = [bool]$alt
                    KeyShift   = [bool]$shift
                    NativeCode = $vk
                    QTKeyCode  = $vk
                    VKeyCode   = $vk
                }
            )
        }
        State  = 0
        States = @( (State $name "middle") )
        UUID   = $UUID_HOTKEY
    }
}

function ClickAction($slot) {
    return [ordered]@{
        Name     = "Click"
        Settings = [ordered]@{ coordSet = "(active)"; slotName = $slot; clickDelayMs = "30" }
        State    = 0
        States   = @( (State $slot "bottom") )
        UUID     = $UUID_CLICK
    }
}

function CalibrateAction($slot) {
    return [ordered]@{
        Name     = "Calibrate"
        Settings = [ordered]@{ coordSet = "(active)"; slotName = $slot }
        State    = 0
        States   = @( (State $slot "bottom") )
        UUID     = $UUID_CALIBRATE
    }
}

function SelectorAction($set) {
    return [ordered]@{
        Name     = "Set Selector"
        Settings = [ordered]@{ coordSet = $set }
        State    = 0
        States   = @( (State "Set $set" "middle") )
        UUID     = $UUID_SELECTOR
    }
}

# ---- PLAY page (page 1) ----------------------------------------------------
$play = [ordered]@{}
# Row 0
$play["0,0"] = HotkeyAction "Toggle UI"   $true  $false $false 85   # Ctrl+U
$play["1,0"] = HotkeyAction "Team Plan"    $true  $true  $false 84   # Ctrl+Alt+T
$play["2,0"] = ClickAction "Bench 7"                                  # filled empty cell
$play["3,0"] = ClickAction "Bench 8"                                  # filled empty cell
$play["4,0"] = HotkeyAction "Mobalytics"   $true  $true  $false 77   # Ctrl+Alt+M
$play["5,0"] = HotkeyAction "Reset View"   $false $false $false 32   # Space
$play["6,0"] = HotkeyAction "Screenshot"   $false $false $false 44   # PrintScreen
$play["7,0"] = HotkeyAction "Record"       $true  $true  $false 82   # Ctrl+Alt+R
# Row 1
$play["0,1"] = HotkeyAction "Item/Augment" $true  $true  $false 73   # Ctrl+Alt+I
$play["1,1"] = HotkeyAction "Prev Opp"     $false $false $false 81   # Q
$play["2,1"] = HotkeyAction "Next Opp"     $false $false $false 82   # R
$play["3,1"] = HotkeyAction "Scout Prev"   $false $false $false 49   # 1
$play["4,1"] = HotkeyAction "Scout Next"   $false $false $false 51   # 3
$play["5,1"] = HotkeyAction "Center Cam"   $false $false $false 32   # Space
$play["6,1"] = HotkeyAction "Overview"     $false $false $false 79   # O
$play["7,1"] = HotkeyAction "Deploy/Bench" $false $false $false 87   # W
# Row 2
$play["0,2"] = HotkeyAction "Buy XP"       $false $false $false 70   # F
$play["1,2"] = ClickAction "Bench 1"
$play["2,2"] = ClickAction "Bench 2"
$play["3,2"] = ClickAction "Bench 3"
$play["4,2"] = ClickAction "Bench 4"
$play["5,2"] = ClickAction "Bench 5"
$play["6,2"] = ClickAction "Bench 6"
$play["7,2"] = HotkeyAction "Sell"         $false $false $false 69   # E
# Row 3
$play["0,3"] = HotkeyAction "Reroll"       $false $false $false 68   # D
$play["1,3"] = ClickAction "Shop 1"
$play["2,3"] = ClickAction "Shop 2"
$play["3,3"] = ClickAction "Shop 3"
$play["4,3"] = ClickAction "Shop 4"
$play["5,3"] = ClickAction "Shop 5"
$play["6,3"] = ClickAction "Shop Lock"
$play["7,3"] = ClickAction "Bench 9"                                  # filled empty cell

# ---- CALIBRATE page (page 2): same grid, click keys -> calibrate keys -------
# Bench 7 mirrors to 2,0 (where the Set Selector used to live), so the Set
# Selector moves to the empty 0,0 on this page.
$calib = [ordered]@{}
$calib["0,0"] = SelectorAction "1080p"     # switch active set during setup
$calib["2,0"] = CalibrateAction "Bench 7"
$calib["3,0"] = CalibrateAction "Bench 8"
$calib["7,3"] = CalibrateAction "Bench 9"
$calib["1,2"] = CalibrateAction "Bench 1"
$calib["2,2"] = CalibrateAction "Bench 2"
$calib["3,2"] = CalibrateAction "Bench 3"
$calib["4,2"] = CalibrateAction "Bench 4"
$calib["5,2"] = CalibrateAction "Bench 5"
$calib["6,2"] = CalibrateAction "Bench 6"
$calib["1,3"] = CalibrateAction "Shop 1"
$calib["2,3"] = CalibrateAction "Shop 2"
$calib["3,3"] = CalibrateAction "Shop 3"
$calib["4,3"] = CalibrateAction "Shop 4"
$calib["5,3"] = CalibrateAction "Shop 5"
$calib["6,3"] = CalibrateAction "Shop Lock"

# ---- Page manifest builder -------------------------------------------------
function PageManifest($actions) {
    return [ordered]@{
        Controllers = @(
            [ordered]@{ Actions = $actions }
        )
    }
}

$playUuid    = New-Uuid
$calibUuid   = New-Uuid
$defaultUuid = New-Uuid
$profileUuid = New-Uuid

$topManifest = [ordered]@{
    Name        = "TFT Full Control XL"
    Version     = "1.0"
    DeviceModel = "20GAT9901"
    DeviceUUID  = ""
    Pages       = [ordered]@{
        Current = $playUuid
        Default = $defaultUuid
        Pages   = @($playUuid, $calibUuid, $defaultUuid)
    }
}

$packageJson = [ordered]@{
    AppVersion      = "6.5.0.0"
    DeviceModel     = "20GAT9901"
    DeviceSettings  = $null
    FormatVersion   = 1
    Name            = "TFT Full Control XL"
    OSType          = "Windows"
    OSVersion       = "10.0.19045"
    RequiredPlugins = @($PLUGIN_UUID, $UUID_HOTKEY)
}

# ---- Stage files on disk ---------------------------------------------------
$stage = Join-Path $root "_profile_stage"
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
$sdProfileDir = Join-Path $stage "Profiles\$profileUuid.sdProfile"
$pagesDir     = Join-Path $sdProfileDir "Profiles"
New-Item -ItemType Directory -Force -Path $pagesDir | Out-Null

function Write-Json($obj, $path) {
    $json = $obj | ConvertTo-Json -Depth 12
    [System.IO.File]::WriteAllText($path, $json, (New-Object System.Text.UTF8Encoding($false)))
}

Write-Json $packageJson (Join-Path $stage "package.json")
Write-Json $topManifest (Join-Path $sdProfileDir "manifest.json")

foreach ($p in @(@($playUuid, $play), @($calibUuid, $calib), @($defaultUuid, [ordered]@{}))) {
    $dir = Join-Path $pagesDir $p[0]
    New-Item -ItemType Directory -Force -Path $dir | Out-Null
    Write-Json (PageManifest $p[1]) (Join-Path $dir "manifest.json")
}

# ---- Validation ------------------------------------------------------------
Write-Host "`n=== Validating ==="
$manifestPath = Join-Path $root "com.yourname.tftdeck.sdPlugin\manifest.json"
$pluginManifest = Get-Content $manifestPath -Raw | ConvertFrom-Json
$declaredUuids = $pluginManifest.Actions | ForEach-Object { $_.UUID }
Write-Host "Plugin declares: $($declaredUuids -join ', ')"

$errors = @()
foreach ($pageName in @("PLAY","CALIBRATE")) {
    $page = if ($pageName -eq "PLAY") { $play } else { $calib }
    foreach ($key in $page.Keys) {
        $parts = $key.Split(',')
        $col = [int]$parts[0]; $row = [int]$parts[1]
        if ($col -lt 0 -or $col -gt 7 -or $row -lt 0 -or $row -gt 3) {
            $errors += "$pageName $key is outside the 8x4 grid"
        }
        $u = $page[$key].UUID
        if ($u -eq $UUID_CLICK -or $u -eq $UUID_CALIBRATE -or $u -eq $UUID_SELECTOR) {
            if ($declaredUuids -notcontains $u) { $errors += "$pageName $key uses undeclared UUID $u" }
        }
    }
}
if ($packageJson.RequiredPlugins -notcontains $PLUGIN_UUID) { $errors += "package.json missing plugin UUID" }

if ($errors.Count -gt 0) {
    Write-Host "VALIDATION FAILED:" -ForegroundColor Red
    $errors | ForEach-Object { Write-Host "  - $_" -ForegroundColor Red }
    exit 1
}
Write-Host "OK: all CLICK/CALIBRATE/SELECTOR UUIDs match the plugin; all coords within 8x4; plugin UUID present."

# ---- Zip -------------------------------------------------------------------
$zipPath = Join-Path $root "TFT_Full_Control_XL.streamDeckProfile"
if (Test-Path $zipPath) { Remove-Item $zipPath -Force }

$zip = [System.IO.Compression.ZipFile]::Open($zipPath, [System.IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($f in Get-ChildItem -Path $stage -Recurse -File) {
        $rel = $f.FullName.Substring($stage.Length).TrimStart('\','/').Replace('\','/')
        [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $f.FullName, $rel) | Out-Null
    }
}
finally { $zip.Dispose() }

Remove-Item $stage -Recurse -Force

Write-Host "`nPacked $zipPath"
$check = [System.IO.Compression.ZipFile]::OpenRead($zipPath)
$check.Entries | ForEach-Object { Write-Host "  $($_.FullName)" }
$hasSdProfile = ($check.Entries | Where-Object { $_.FullName -match "\.sdProfile/" }).Count -gt 0
$check.Dispose()
if (-not $hasSdProfile) { Write-Host "ERROR: no .sdProfile folder in archive" -ForegroundColor Red; exit 1 }
Write-Host "`nProfile UUID: $profileUuid  | PLAY: $playUuid  | CALIBRATE: $calibUuid  | DEFAULT: $defaultUuid"
