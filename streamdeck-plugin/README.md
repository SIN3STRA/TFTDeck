# TFTDeck — Stream Deck plugin (+ XL profile)

A mouse-coordinate **calibration + click** tool for Stream Deck. You press one key
to **record** where your cursor is for a named slot, and another key to **move the
cursor there and click**. Coordinates persist between sessions and are shared across
every key and page.

Built for Windows with C# / .NET 8, [BarRaider's StreamDeck-Tools](https://github.com/BarRaider/streamdeck-tools)
**v6.3.0**, and Newtonsoft.Json 13.0.3.

> Namespace is `com.yourname.tftdeck` everywhere (plugin manifest **and** profile).
> Rename later by find/replacing that string across the repo.

## Scope guard (by design)

This plugin **only moves the cursor and clicks where you explicitly calibrated**.

- No screen reading, no screenshots, no pixel/colour sampling.
- No game-memory reading, no overlays.
- No automation loops, no macros, no recommendations.
- **One key press = one cursor move + one left click.** That's the whole contract.

The entire OS-touching surface is three Win32 calls (`GetCursorPos`, `SetCursorPos`,
`SendInput`) in [`src/Native.cs`](src/Native.cs). There is nothing else it *can* do.

## The three actions

| Action | What a key press does |
|---|---|
| **Calibrate** | `GetCursorPos` → save `{set, slot} → {x,y}` into **global** settings. Title shows `Slot\nX,Y` (or `not set`). |
| **Click** | Look up `{set, slot}` → `SetCursorPos` → wait *clickDelayMs* (default 30) → `SendInput` left click. If not calibrated: shows `not set`, does nothing. |
| **Set Selector** | Writes `activeSet` into global settings. Keys left on `(active)` follow it. |

### Coordinate-set resolution (the `(active)` rule)

Each Calibrate/Click key has a **Coordinate Set** field:

- `(active)` (default) → the key follows whatever the **Set Selector** last activated.
- an explicit name (`1080p`, `1440p`, …) → the key is **pinned** to that set and ignores the selector.

So you can run one key bound to a fixed resolution *and* a row of keys that all
switch together when you press a Set Selector. During setup, leaving everything on
`(active)` means a single Set Selector decides which resolution you're calibrating.

### Persistence

All data lives in the plugin's **global settings** (`SetGlobalSettingsAsync` /
`ReceivedGlobalSettings`), so the Calibrate key (writer) and Click key (reader) on
different keys/pages share one store, and it survives Stream Deck restarts:

```json
{
  "activeSet": "1080p",
  "sets": {
    "1080p": { "Shop 1": { "x": 100, "y": 200 }, "Bench 1": { "x": 50, "y": 700 } },
    "1440p": { "...": "..." }
  }
}
```

## Build

Requirements: **.NET 8 SDK**, Windows x64.

```bat
:: compile only
dotnet build -c Release src\TftDeck.csproj

:: full publish + package into com.yourname.tftdeck.streamDeckPlugin
build.bat
```

`build.bat` publishes **self-contained win-x64** (so the plugin runs even without a
.NET runtime installed) into the `com.yourname.tftdeck.sdPlugin` folder, then zips
that folder (folder at archive root) into `com.yourname.tftdeck.streamDeckPlugin`.

Other scripts:
- `gen-icons.ps1` — regenerates the placeholder PNG icons (1x + @2x).
- `pack-plugin.ps1` — zips the `.sdPlugin` folder (forward-slash entries).
- `build-profile.ps1` — regenerates **and validates** `TFT_Full_Control_XL.streamDeckProfile`.
- `selftest/` — a tiny console that calls the real `Native.cs` P/Invoke and proves a
  record → move → verify round trip without Stream Deck (`cd selftest && dotnet run -c Release`).

## Install order

1. **Install the plugin first:** double-click `com.yourname.tftdeck.streamDeckPlugin`.
   Stream Deck installs it and the three actions appear under the **TFTDeck** category.
2. **Then import the profile:** double-click `TFT_Full_Control_XL.streamDeckProfile`
   (Stream Deck XL must be connected). The profile references the plugin's action
   UUIDs, so it only resolves correctly if the plugin is already installed.

## First-run setup

The included **XL profile** already gives you two pages (PLAY + CALIBRATE). If you're
building pages by hand, the pattern is:

1. **Make a Setup (Calibrate) page.** Add one **Calibrate** key per slot. Leave its
   Coordinate Set on `(active)` and set its Slot Name (e.g. `Shop 1`). Add one **Set
   Selector** key and set it to the resolution you're calibrating (e.g. `1080p`).
2. **Pick the set:** press the Set Selector once (title shows `Set 1080p *`).
3. **Record each slot:** hover your mouse over the real on-screen position for a slot,
   then press its Calibrate key. The title flips from `Shop 1\nnot set` to
   `Shop 1\n1234,567`. Repeat for every slot.
4. **Make a Play page.** Add **Click** keys bound to the same Slot Names (Coordinate
   Set `(active)`). Pressing one moves the cursor to that slot and clicks.
5. **Multiple resolutions:** change the Set Selector to `1440p`, re-hover and
   re-calibrate each slot. Now switching the active set repoints every `(active)` key.

In the shipped profile, **page 2 (CALIBRATE)** mirrors **page 1 (PLAY)**: each
Calibrate key sits in the same grid position as its matching Click key, and is titled
with its slot name. A Set Selector lives at `2,0` on the calibrate page.

## Notes / things verified against the restored package

- **StreamDeck-Tools v6.3.0** was used (reflected the restored DLL to confirm the API).
- **PI → plugin hook:** in v6.3.0 this is the `Connection.OnSendToPlugin` **event**
  (`SDEventReceivedEventArgs<SendToPlugin>`), *not* a `SendToPlugin(JObject)` override.
  Wired and commented in [`src/TftActionBase.cs`](src/TftActionBase.cs).
- **Entry point:** `SDWrapper.Run(args, null)` — v6.3.0's signature is
  `Run(string[], IUpdateHandler)`; we pass `null` (no auto-updater).
- **Base class:** `KeypadBase`, ctor `(ISDConnection, InitialPayload)`. Overrides
  `KeyPressed` / `KeyReleased` / `ReceivedSettings` / `ReceivedGlobalSettings` match
  the restored signatures.
- **DPI:** the process is set Per-Monitor-v2 DPI aware at startup so `GetCursorPos`
  and `SetCursorPos` use the same physical pixels — calibrate at the same display
  scaling you click at.
- **Profile hotkeys:** the native `com.elgato.streamdeck.system.hotkey` keys use
  `VKeyCode`/`NativeCode`/`QTKeyCode` set to the Windows virtual-key code (correct for
  letters/digits/space). Exotic keys like **PrintScreen** may need a one-time re-press
  of the binding in the Stream Deck UI if they don't fire.

## Extending the slot list

Slots ship as **Shop 1–5, Shop Lock, and Bench 1–9**. To add more (e.g. `Bench 10`),
edit the `SLOTS` array in [`pi/common.js`](com.yourname.tftdeck.sdPlugin/pi/common.js)
— one place — and they appear in the Calibrate/Click dropdowns. (Slot names are free
text too, so the plugin already accepts any slot you type even before adding it there.)

The XL profile places all 9 bench Click keys on the PLAY page (Bench 1–6 in row 2;
Bench 7/8/9 in the spare cells `2,0`, `3,0`, `7,3`) and mirrors them as Calibrate keys
on the CALIBRATE page, where the Set Selector sits at `0,0`.
