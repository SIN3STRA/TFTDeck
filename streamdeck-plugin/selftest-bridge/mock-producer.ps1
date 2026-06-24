# Connects to the plugin's bridge as a fake Overwolf producer and pushes a realistic
# shop/bench snapshot every 2 seconds (the plugin treats data older than 6s as stale,
# so this keeps HasData == true continuously). Lets us test "does the deck freeze
# when live data is flowing" WITHOUT needing Overwolf/GEP/the whitelist at all --
# just the plugin's own WebSocket bridge, which is always running on 49321.
#
# Ctrl+C to stop. Uses champion names already cached from earlier selftest runs so
# this isolates page-switch behavior from first-time network art fetches.

$uri = [Uri]"ws://127.0.0.1:49321/tft"
$ws = New-Object System.Net.WebSockets.ClientWebSocket
$cts = New-Object System.Threading.CancellationTokenSource
$ws.ConnectAsync($uri, $cts.Token).GetAwaiter().GetResult()
Write-Host "Connected to bridge as a mock producer. Ctrl+C to stop."

$champs = @("TFT_Garen","TFT14_Warwick","TFT16_Sion","TFT_Ahri","TFT_Jinx")
$n = 0
while ($ws.State -eq 'Open') {
  $n++
  $bench = @{}
  for ($i = 1; $i -le 9; $i++) { $bench["$i"] = $champs[$i % $champs.Length] }
  $snapshot = @{
    shop = @($champs[0], $champs[1], $champs[2], $champs[3], $champs[4])
    bench = $bench
    gold = 32 + ($n % 10)
    level = 7
    stage = "3-$($n % 7 + 1)"
    shopVisible = $true
    isTft = $true
  } | ConvertTo-Json -Compress

  $bytes = [System.Text.Encoding]::UTF8.GetBytes($snapshot)
  $ws.SendAsync([ArraySegment[byte]]::new($bytes), 'Text', $true, $cts.Token).GetAwaiter().GetResult() | Out-Null
  Write-Host "$(Get-Date -Format 'HH:mm:ss.fff') pushed snapshot #$n"
  Start-Sleep -Seconds 2
}
