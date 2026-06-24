# TFTDeck changelog

## Cleanup + macro buttons (this round)

**Plugin (reinstall `com.yourname.tftdeck.streamDeckPlugin`):**

- **Removed all green-checkmark success feedback.** Every `Connection.ShowOk()` call was
  deleted, so pressing any key now acts silently. `ShowAlert()` is kept *only* for
  genuine "can't act" failures (a position that isn't calibrated yet). Files changed:
  - `src/ClickAction.cs` (KeyPressed)
  - `src/CalibrateAction.cs` (KeyPressed — feedback is now the title update to the coords)
  - `src/SetSelectorAction.cs` (KeyPressed)
  - `src/Actions/LiveActionBase.cs` (`BuyCalibratedSlot`)
  - (the new macro buttons were written without any `ShowOk` from the start)
- **Default slot images redesigned.** Removed the person/avatar silhouette. Empty/no-data
  shop and bench keys now show a TFT-flavored card (slate gradient + a faint hex — the
  board motif) with the slot label and "no data". **Shop slots are tinted subtly green**
  so they read as buy slots; bench slots stay neutral slate.
  (`src/Bridge/KeyImages.cs` → `ChampSlotDataUri`.)
- **Five new draggable actions** (each appears by name in the Stream Deck action list,
  with a matching drawn glyph): **Buy XP** (green chevrons), **Reroll Shop** (green
  refresh), **Lock Shop** (gold lock), **Sell** (grey coin), **Open Team Planner** (teal
  clipboard). Each presses a *calibrated* position (calibrate it once with the Calibrate
  action using the matching slot name), reusing the existing calibrate/click pipeline —
  no automation. Future per-button logic (e.g. an in-game keybind for Team Planner) has a
  clearly marked spot. Files: `src/MacroActions.cs`, `src/Bridge/KeyImages.cs`
  (`MacroDataUri` + glyphs), `pi/macro.html`, manifest entries, `pi/common.js` (added the
  five slot names to the Calibrate dropdown), `branding/icons/*` (generated glyph icons).

**Prior feedback fixes (same session, already in this build):**
- Anvil/item units (Component/Completed anvils) now resolve to real art — fixed a
  JSON-null fallback bug so `tileIcon`-only units no longer show "?".
- Owned-glow is brighter/wider/faster, and matching bench copies glow in sync with the shop.
- Win/loss streak only counts real PvP combats (triggers on the results map changing, not
  on stage change) — no more counting planning/PvE rounds.
- Bench keys show the unit's current star level (silver/gold pips).
- Tier-up shows a silver (2★) / gold (3★) corner star.

**Overwolf app:** unchanged this round. (The streak fix was app-side in a prior step;
reload the app if you haven't since.)

## Next stage
See [`NEXT_STAGE_PLAN.md`](NEXT_STAGE_PLAN.md) — feasibility + plan for game-stage modes,
bench→board deployment, multi-size deck support, and SD+ dials. Not built yet.
