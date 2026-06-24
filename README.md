# TFTDeck

Show **live** Teamfight Tactics shop/bench champion artwork and gold/stage on an
Elgato Stream Deck. All game data comes from **Overwolf's Game Events Provider
(GEP)** — a legitimate, documented source. **No OCR. No memory reading.**

```
   ┌────────┐   GEP    ┌──────────────┐   WebSocket    ┌──────────────────┐   keys
   │  TFT   │ ───────▶ │ Overwolf app │ ─────push────▶ │ Stream Deck      │ ──────▶  🟦🟦🟦
   │ (game) │  events  │ (this repo)  │  127.0.0.1     │ plugin (C#)      │          shop/bench
   └────────┘          └──────────────┘                └──────────────────┘          + gold/stage
                         normalizes &                     hosts the WS
                         pushes snapshots                  SERVER + renders keys
```

**Data flow:** `TFT → Overwolf GEP → Overwolf app → local WebSocket → SD plugin → keys`

> ### One design note up front: who hosts the WebSocket
> The brief asked the Overwolf app to *host* a WebSocket server and the plugin to be
> the client. **Overwolf can't host a WebSocket server** — `overwolf.web.server` is
> HTTP-only and its WebSocket API (`overwolf.web.websocket` / native `WebSocket`) is
> **client-only**. So the two TCP roles are inverted *without changing the data
> flow*: the **Stream Deck plugin hosts the WS server** on `ws://127.0.0.1:49321/tft`,
> and the **Overwolf app is the client** that pushes each normalized snapshot. This is
> the standard, natively-supported Overwolf↔Stream Deck pattern. Everything stays on
> loopback; nothing leaves the machine.

---

## Compliance rules (do not violate)

- **NO augments — ever.** The app subscribes to exactly
  `['store','bench','me','match_info']` (see
  [`overwolf-app/js/gep.js`](overwolf-app/js/gep.js)). The `augments` feature is
  never requested, stored, or displayed. Overwolf's own docs warn that using it
  violates Riot's ToS and is bannable. The `Live Stat` action offers **gold / level /
  stage only**.
- **A mirror, not an advisor.** Every surface shows only what *is* in the shop/bench
  and the raw gold/level/stage. There is no "buy this" highlighting, ranking,
  win-rate overlay, or any real-time recommendation anywhere in the code.
- **No automation.** The live actions are display-only — pressing a live key never
  moves the cursor or clicks. The pre-existing **Calibrate/Click** actions still do
  manual cursor-move-and-click *only* where the user calibrated, unchanged.
- **Local only.** The bridge binds to `127.0.0.1`. No external endpoints; no user
  data leaves the machine.

---

## The three parts (deliverables)

| Part | Location | What it is |
|------|----------|------------|
| **1. Overwolf app** | [`overwolf-app/`](overwolf-app/) | Subscribes to TFT GEP, normalizes state, shows a visible window, pushes to the bridge. |
| **2. Bridge + test** | [`bridge-test/`](bridge-test/) | The WS contract + a Node test client and an offline mock producer. (The server itself lives in the plugin — see the design note.) |
| **3. Stream Deck plugin** | **`streamdeck-plugin/`** | The existing `com.yourname.tftdeck` plugin, **extended** with the bridge server, champion-art resolver, and 3 live actions. Build → `com.yourname.tftdeck.streamDeckPlugin`. |

> The Stream Deck plugin in [`streamdeck-plugin/`](streamdeck-plugin/) is the original
> TFT clicker plugin (Calibrate/Click/Set Selector) extended with the bridge server and
> the three live actions — renamed to TFTDeck (`com.yourname.tftdeck`).

### The normalized wire contract

```json
{
  "shop": ["TFT_Jinx", null, "TFT14_Warwick", null, "TFT_Ahri"],
  "bench": { "1": "TFT_Garen", "9": "TFT16_Sion" },
  "gold": 32, "level": 7, "stage": "3-3",
  "shopVisible": true, "isTft": true,
  "board": ["TFT_Garen", "TFT16_Sion"],
  "tierUp": ["TFT_Garen"]
}
```

`shop` is always length 5 (`null` = empty/sold/hidden). `bench` is **sparse** (only
filled slots; keys are slot numbers as strings). `board` = champions on your board
(your composition); `tierUp` = champions where buying a copy now completes a star
upgrade (you hold 2+ one-stars across board+bench). These drive the deck's
**board-match badge** and **tier-up pulse** — both mirror state the game itself
already shows. Still no augments.

---

## Install & run order

Start things in this order:

1. **Build/install the Stream Deck plugin** (it hosts the bridge server, so it should
   be up first):
   ```bat
   cd streamdeck-plugin
   build.bat
   ```
   Double-click the produced `com.yourname.tftdeck.streamDeckPlugin` to install it
   in the Stream Deck app. Drag **Live Shop Slot / Live Bench Slot / Live Stat** onto
   keys and pick the slot/stat in each key's settings. (Calibrate/Click are unchanged.)
2. **Start TFT** (the League client → Teamfight Tactics).
3. **Load the Overwolf app** as an unpacked dev extension (see
   [`overwolf-app/README.md`](overwolf-app/README.md)). It auto-opens when a
   LoL-family game is detected and starts pushing to the plugin.
4. Your keys now mirror the live shop/bench art and gold/level/stage.

**Test without a live game (handy for the plugin):**
```bash
cd bridge-test && npm install
node mock-overwolf.js     # pretends to be Overwolf/TFT and pushes a scripted game
node test-client.js       # (other terminal) prints the rebroadcast snapshots
```
Your Stream Deck keys update on each mock frame.

---

## Champion name → art

GEP champion names look like `TFT_Garen`, `TFT14_Warwick`, `TFT16_Sion` — the set
prefix varies every set. **Art source: CommunityDragon** (decided after testing; see
why below). Resolver: [`streamdeck-plugin/src/Bridge/ChampionArt.cs`](streamdeck-plugin/src/Bridge/ChampionArt.cs).

Resilient matcher (never crashes on an unknown name):
1. **direct** `apiName` match (CommunityDragon keys champions by the exact GEP
   `apiName`, e.g. `TFT16_Sion`);
2. **normalized** match — strip the `TFTxx_` prefix and match the base name (e.g.
   `garen`), preferring the **newest** set's art;
3. **placeholder** — a generated "?" + short-name icon.

Resolved images are cached on disk under
`%APPDATA%\TFTDeck\champ-cache`. CommunityDragon serves textures transcoded to
PNG, so `.tex`/`.dds` asset paths are requested as `.png`.

**Why CommunityDragon over Data Dragon:** Data Dragon's `tft-champion` catalog is
unreliable/stale for the current set and its keys don't match the GEP `apiName` form
1:1 across sets. CommunityDragon's TFT catalog
(`https://raw.communitydragon.org/latest/cdragon/tft/en_us.json`) is keyed by the
**same `apiName` GEP emits**, so it maps cleanly for every set including the newest.
(Data Dragon remains the right source for tactician/trait art in the separate
reference-art work.)

---

## Troubleshooting

- **`setRequiredFeatures` keeps failing right after launch** — expected. GEP often
  rejects the first attempts. The retry loop in `gep.js` retries every 2s until it
  succeeds (usually within a few seconds of the game loading).
- **Wrong game detected / nothing pushes** — LoL, TFT, and TFT-PBE **share GEP class
  id 5426**; there is no separate TFT GEP id. The app only pushes when
  `match_info.game_mode` contains `tft` (`snap.isTft`). If `isTft` stays false, log
  `GEP.rawState()` in the app console to see what `game_mode` reports. (Note: `21570`
  is TFT's separate *status* id, not a GEP id.)
- **Bench slots seem to be missing** — bench is **sparse** by design; an absent slot
  simply has no champion. `LiveState` and the bench action handle gaps (e.g. slot 9
  present while 7/8 are absent).
- **Champion shows a "?" placeholder** — the name didn't match any present set (older
  sets get pruned from CommunityDragon `latest`). The base-name fallback covers most
  cases; a true miss degrades to the placeholder rather than crashing. Names are
  passed through verbatim, so check the app console for the raw `name`.
- **Keys show "no data"** — the plugin (WS server) has no fresh snapshot: the Overwolf
  app isn't running/connected, or you're not in a TFT game. The client auto-reconnects
  every 2s. Calibrate/Click keep working regardless.
- **GEP payloads look double-encoded** — many GEP values are *strings containing JSON*
  (sometimes doubly). The app parses defensively (`deepParse`) and the plugin parses
  defensively (`LiveState.FromJson`). Trust the live payload over the docs.
- **PI ↔ plugin messaging (StreamDeck-Tools v6.3.0)** — the PI→plugin hook is the
  `Connection.OnSendToPlugin` **event** (`SDEventReceivedEventArgs<SendToPlugin>`),
  not a `ReceivedSendToPlugin`/`SendToPlugin(JObject)` override. The live actions use
  only the standard `didReceiveSettings`/`setSettings` flow, so they don't need it.
- **Port already in use** — the bridge is `127.0.0.1:49321`. Change it in both
  [`overwolf-app/js/bridge.js`](overwolf-app/js/bridge.js) and
  `streamdeck-plugin/src/Bridge/BridgeServer.cs` if it clashes.

---

## Live GEP findings (verified in-game, Set 17) — docs vs reality

Confirmed by running against a live TFT match:

| Field | Docs said | Actually delivered |
|---|---|---|
| `store.shop_pieces` | 5 slots, `"Sold"` after buy | ✅ as documented (`TFT17_*` names) |
| `bench.bench_pieces` | sparse slots | ✅ as documented |
| `me.gold` | `gold` | ✅ delivered (string, e.g. `"19"`) |
| `me.xp` / level / health | `xp:{level,…}`, `health` | ❌ **not delivered** — `me` returns only `summoner_name` + `gold` |
| `match_info.round_type` | `{stage:"3-3",…}` | ✅ delivered (stage works) |
| `match_info.game_mode` | `"tft"` | delivered as **`"TFT"`** (uppercase); detection is case-insensitive |

Two things the live payload forced:

- **Augment data arrives uninvited.** Even though we never subscribe to `augments`, the
  `me` feature bundles `picked_augment` and a nested `augment_1/2/3` block. The app now
  **scrubs every augment-named key at ingestion** (`stripAugments` in `gep.js`), so it's
  never stored, normalized, or pushed — compliance preserved.
- **Game id is 21570, not 5426.** TFT must be declared as `21570` (`215701` = PBE) in the
  manifest; `5426` (League) alone made the app blind to TFT even though Overwolf saw it.
- **No player level via GEP** in this build → the Live Stat action offers **Gold / Stage**
  only (Level removed; the code still supports it if a future patch emits it).
- **Heartbeat required.** GEP emits only on change, so the app re-pushes the latest
  snapshot every 2s to keep keys from flickering to "no data" during quiet phases.

## What was verified here vs. what needs your live game

Built and **machine-verified** (no TFT/Overwolf/hardware required):
- The C# plugin compiles and packs to a `.streamDeckPlugin` (all 6 actions).
- `bridge-test/selftest` (in `streamdeck-plugin/selftest-bridge`) proves: defensive
  `LiveState` parsing (sold/sparse/junk), the live **WS server round-trip +
  rebroadcast**, and **CommunityDragon champion-art resolution** for real GEP names
  (`TFT_Garen` → a real 512×512 PNG; unknown name → placeholder).

Needs **your** running TFT + Overwolf + Stream Deck to confirm (the Phase 1/3 live
checks): GEP delivering live shop/bench/gold/stage, and an in-game shop change moving
the key art. The offline `mock-overwolf.js` exercises the entire plugin path in the
meantime.
