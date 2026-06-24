# Packs com.yourname.tftdeck.sdPlugin into a .streamDeckPlugin archive with the
# .sdPlugin FOLDER at the archive root, using forward-slash entry names.
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

$ErrorActionPreference = "Stop"
$root    = Split-Path -Parent $MyInvocation.MyCommand.Definition
$plugin  = Join-Path $root "com.yourname.tftdeck.sdPlugin"
$zipPath = Join-Path $root "com.yourname.tftdeck.streamDeckPlugin"
$folderName = "com.yourname.tftdeck.sdPlugin"

if (Test-Path $zipPath) { Remove-Item $zipPath -Force }

$zip = [System.IO.Compression.ZipFile]::Open($zipPath, [System.IO.Compression.ZipArchiveMode]::Create)
try {
    $files = Get-ChildItem -Path $plugin -Recurse -File
    foreach ($f in $files) {
        $rel = $f.FullName.Substring($plugin.Length).TrimStart('\','/').Replace('\','/')
        $entryName = "$folderName/$rel"
        [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $f.FullName, $entryName) | Out-Null
    }
}
finally {
    $zip.Dispose()
}

Write-Host "Packed $zipPath"
# Show the first few entries so you can confirm the folder is at the archive root.
$check = [System.IO.Compression.ZipFile]::OpenRead($zipPath)
$check.Entries | Select-Object -First 5 -ExpandProperty FullName
$check.Dispose()
