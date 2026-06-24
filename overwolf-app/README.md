# TFTDeck — Overwolf app (Phase 1 + bridge client)

A minimal Overwolf app that subscribes to the **documented** TFT Game Events
Provider (GEP) features, normalizes the live game state, shows it in a visible
window (and the console), and pushes it to the local Stream Deck bridge.

**Data flow:** `TFT → Overwolf GEP → this app → local WebSocket → Stream Deck plugin → keys`

## Compliance (read this)

- **NO augments.** `REQUIRED_FEATURES` in [`js/gep.js`](js/gep.js) is exactly
  `['store','bench','me','match_info']`. We never subscribe to, store, or display
  the `augments` feature — Overwolf's own docs warn it violates Riot ToS.
- **Mirror, not advisor.** The app only shows what *is* in the shop/bench and the
  raw gold/level/stage. No buy-this highlighting, rankings, or win-rates.
- **No OCR, no memory reading.** Everything comes from GEP.
- **Local only.** The bridge connects to `127.0.0.1` only; nothing leaves the machine.

## Why this app is a WebSocket *client*, not a server

The original plan had the Overwolf app *host* a WebSocket server. **Overwolf cannot
do that:** `overwolf.web.server` is HTTP-only, and the WebSocket APIs
(`overwolf.web.websocket` / native `WebSocket`) are **client-only**. So the roles
are inverted without changing the data flow: the **Stream Deck plugin hosts the WS
server** on `ws://127.0.0.1:49321/tft`, and this app is the **client** that connects
and pushes each normalized snapshot. See [`js/bridge.js`](js/bridge.js).

## Files

| File | Purpose |
|------|---------|
| `manifest.json` | Overwolf app manifest. Targets the LoL-family GEP id **5426** (shared by LoL/TFT/TFT-PBE). |
| `js/gep.js` | GEP subscription + `setRequiredFeatures` retry loop + defensive (double-encoded) JSON parsing + normalizer. |
| `js/bridge.js` | Native-WebSocket client that pushes snapshots to the plugin's local server. |
| `js/background.js` | Controller: game detection, wires GEP → Bridge, keeps latest snapshot. |
| `windows/ingame.html` + `js/ingame.js` | Visible window showing live shop/bench/gold/level/stage + log. |

## The normalized snapshot (the wire contract)

```json
{
  "shop": ["TFT_Garen", null, "TFT14_Warwick", null, "TFT_Ahri"],
  "bench": { "1": "TFT_Garen", "9": "TFT16_Sion" },
  "gold": 32,
  "level": 7,
  "stage": "3-3",
  "shopVisible": true,
  "isTft": true
}
```

- `shop` is always length 5; a sold/empty/hidden slot is `null`.
- `bench` is **sparse** — only filled slots appear (keys are slot numbers as strings).
- `gold`/`level` are integers or `null`; `stage` is a string like `"3-3"` or `null`.

## Load as an unpacked dev app

1. Install the **Overwolf** client and make sure TFT (League client) is installed.
2. Open Overwolf → **Settings → About → Development options** (enable “I am a developer”).
3. Open the **Overwolf dev tools / Packages** view → **Load unpacked extension**
   (a.k.a. *Install local extension*) and select this `overwolf-app/` folder
   (the folder that contains `manifest.json`).
4. The app appears in your tray/dock. Start TFT — the app auto-opens its window
   when a LoL-family game (which includes TFT) is detected.
5. Open the app's dev console (right-click the window → Inspect, or via Overwolf's
   dev tools) to watch the `[GEP]` and `[Snapshot]` logs.

## Phase 1 success check

With TFT running and in a game:
- The visible window shows the **5 shop champions**, **bench champions**, **gold**,
  **level**, and **stage**, updating live.
- The console prints `[Snapshot] … shop=[…] bench={…}` on every GEP update.
- Champion names arrive in the form `TFT_Garen`, `TFT14_Warwick`, `TFT16_Sion`
  (the set prefix varies). The plugin handles mapping these to art.

> **Trust the live payload.** GEP values are often *strings containing JSON* (and
> sometimes double-encoded). `js/gep.js` parses defensively via `deepParse()`. If a
> field differs from the docs, the normalizer logs the raw state — check the
> console and adjust the field readers in `gep.js`.

## Troubleshooting

- **`setRequiredFeatures` fails repeatedly at first** — expected. The retry loop in
  `gep.js` keeps trying every 2s until GEP is ready (usually within a few seconds of
  the game loading).
- **Nothing shows / wrong game** — LoL and TFT share GEP id 5426. We only push to the
  bridge when `match_info.game_mode` contains `tft` (`snap.isTft`). If `isTft` stays
  false, log `GEP.rawState()` to see what `game_mode` actually reports.
- **Bridge says disconnected** — the Stream Deck plugin (the WS server) isn't running
  yet. Start Stream Deck with the plugin installed; the client auto-reconnects every 2s.
- **Bench slots missing** — bench is intentionally sparse; absent slots simply have no
  champion.
