# TFTDeck — how to test after changes

The system has **two independently-deployed halves**. The #1 gotcha is forgetting
to redeploy the half you changed:

| If you changed… | You must… |
|---|---|
| **Plugin** C# (`streamdeck-plugin/src/**`) or icons | **Rebuild + reinstall** the plugin |
| **Overwolf app** JS/HTML (`overwolf-app/**`) | **Reload unpacked + relaunch** the app |
| Both | Do both |

---

## A. Redeploy the plugin (after any C# / icon change)

1. Build + pack:
   ```
   cd E:\Claude\TFTDeck\streamdeck-plugin
   build.bat
   ```
2. **Double-click** `com.yourname.tftdeck.streamDeckPlugin` to (re)install. Stream Deck
   swaps the running plugin. (Same UUID, so keys & calibration are kept.)

> Reloading the Overwolf app does **not** update the plugin, and vice-versa.

## B. Redeploy the Overwolf app (after any JS/HTML change)

1. Overwolf dev dashboard → **Load unpacked** → select `E:\Claude\TFTDeck\overwolf-app`
   (a plain Relaunch can miss file changes; Load unpacked is the safe path).
2. Click **Relaunch**.

---

## C. Offline test — drive the deck with no game, no Node

Proves the whole plugin path (art, rarity, owned-glow, tier-up star) on real hardware.

1. Make sure the **plugin is installed** (step A) and you have a few **Live Shop Slot**
   keys placed (slots 1–5).
2. Make sure the **Overwolf app is NOT also pushing** (close it or stay out of a game) —
   two producers fight and the keys flicker.
3. Run the mock:
   ```
   cd E:\Claude\TFTDeck\streamdeck-plugin\mock-producer
   dotnet run
   ```
4. Watch the shop keys cycle (~2.5s/frame):
   - own 1 Garen → Garen key gets the **pulsing glow**
   - own 2 Garen → glow **+ silver star** (buying = 2★)
   - carousel frame → keys blank
   - Jinx → **gold star** (buying = 3★)
   `Ctrl+C` to stop.

## D. Live test — in a real TFT match

1. Redeploy whichever halves changed (A and/or B).
2. Get into a match and build a comp (collect duplicates).
3. Shop keys should glow when you own the champ, and show a silver/gold star when a
   buy would upgrade.

### Live diagnostics (Overwolf → Inspect: background → Console)

- Watch the data the app computes:
  ```
  [Snapshot] … shop=[…] bench={…} owned=[…] tierUp={…}
  ```
- Inspect a raw GEP feature if something looks wrong, e.g.:
  ```js
  GEP.rawState().board     // board_pieces (cell_NN -> { name, level })
  GEP.rawState().me        // me feature
  ```
- If `owned`/`tierUp` are populated but keys don't react → the **plugin** is stale
  (redo step A). If they're empty → a **data/parse** issue (paste the line to debug).

---

## Quick reference — what shows where

- **Shop keys:** champion art + rarity frame; **pulsing glow** if you own the champ
  (board or bench); **silver/gold star** if buying completes a 2★/3★.
- **Bench keys:** champion art + rarity frame only (no glow/star — you already know
  your bench).
- **Stat keys:** gold / stage (level isn't exposed by GEP).
