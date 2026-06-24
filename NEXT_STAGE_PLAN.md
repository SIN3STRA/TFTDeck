# TFTDeck — Next-stage development plan

Feasibility review + implementation plan. **Nothing here is built yet.** Grounding
facts this plan assumes (all already true in the project):

- **Data source:** Overwolf GEP via the local bridge. Confirmed-live features:
  `store` (shop_pieces), `bench` (bench_pieces incl. star level), `board`
  (board_pieces incl. star level), `me` (gold; *not* xp/health), `match_info`
  (`round_type` {name:"PVP", type, native_name, stage}, `round_outcome` per-player
  map, `battle_state.in_progress`, `match_state.in_progress`, `item_select`,
  `god_names`/`god_picked_favor`, `opponent`). **No augments, ever.**
- **Action model:** read-only mirror + *manual calibrated clicks* (one move + one
  click to a position the user calibrated). No automation, no OCR, no memory reading.
- **Plugin:** StreamDeck-Tools v6.3.0; supports Keypad and Encoder (dial) actions,
  multi-actions, and programmatic profile switching.

Guiding principle for every item below: **prefer GEP + manual calibration over OCR/
screen-capture; prefer user-controlled modes over fragile auto-detection; never do a
destructive action (buy/sell/reroll) without a deliberate, single, guarded press.**

---

## A. Multiple game stages / special set interactions

**Is it possible?** Partially, and enough to be useful. We can derive a *coarse* phase
from GEP without OCR:

| Phase | Signal (GEP) | Reliability |
|---|---|---|
| Combat | `battle_state.in_progress == true` | good |
| Planning / shop | `store.shop_visible` true & not in combat | good |
| Carousel / shared draft | `round_type.type`/`native_name` carousel markers | medium |
| Anvil / item choice | `match_info.item_select` non-null | medium (field was null when idle) |
| God / set mechanic (Set 17) | `god_names`, `god_picked_favor` present | set-specific, medium |
| Augment picking | — | **we deliberately don't touch augments** |

**Does it need OCR/image detection?** No — and we should *not* add it. The coarse
signals above cover the phases that matter for a control surface. Anything not cleanly
exposed (augment screens, novel set mechanics) is handled by a **manual mode button**
rather than guessed.

**Auto page-switch vs manual mode buttons?** Manual first. Auto-switching the deck
mid-action is the scary failure mode (deck flips to the board grid just as you tap
"buy"). Recommended design:

- **Manual "Mode" keys** are the source of truth: `Shop`, `Bench`, `Board`, `Scout`,
  `Info`. These switch Stream Deck pages/profiles predictably.
- A **read-only Phase indicator key** shows the GEP-detected phase (Planning / Combat /
  Carousel / Choice). It *informs*, it doesn't act.
- **Optional auto-follow** (off by default): a toggle that lets the detected phase
  switch modes for you, for users who trust it. Easy to turn off the moment it
  misfires.

**Safest across sets:** lean on the set-agnostic signals (`battle_state`,
`shop_visible`). Treat set-specific mechanics (gods, anvils) as a generic "Choice"
mode, detected if the field exists, otherwise reached by a manual key. Never hard-code
a set's mechanic into core logic.

**Proposed page/mode structure**

```
[ Mode row ]  Shop | Bench | Board | Scout | Info        (+ Phase indicator, read-only)
   Shop  page → live shop x5 + Buy XP / Reroll / Lock / gold / stage
   Bench page → live bench x9 + Sell + (Deploy entry, see B)
   Board page → deploy grid (see B) + Back
   Scout page → opponent / player scout controls
   Info  page → gold / stage / streak / (future) trait tracker
```

**Smallest useful first version:** the **Mode keys + Phase-indicator key**, manual
switching only (no auto-follow). New action `Mode Switch` (PI picks target page/profile)
+ `Phase Indicator` (read-only, driven by a new `phase` field added to the bridge
snapshot, computed from `battle_state`/`shop_visible`/`round_type`). Low risk, immediate
value, and it lays the page scaffolding the other features need.

---

## B. Bench → board deployment grid

**Desired flow:** tap bench unit → deck shows board grid → tap a hex → unit is placed →
deck returns.

**Double-tap detection?** Yes, technically (track time between `keyDown`s per key,
~350–450 ms window). **But I recommend single-tap "select" instead** — double-tap on a
Stream Deck is easy to misfire and hard to discover. Single-tap-to-select is clearer and
safer. (Double-tap can be an opt-in later.)

**Click-and-drag bench→board — possible/reliable?** Possible. TFT uses drag-to-place,
which we can synthesize with `Native`: mouse-down at the calibrated bench position →
move to the calibrated hex (ideally in a couple of intermediate steps so the game
registers the drag) → mouse-up. This needs `Native` extended with separate
`LeftDown()` / `LeftUp()` (currently we only do a combined click). Reliability is
**good but timing-sensitive** — drags can drop early if the move is too fast; the
intermediate-step move and a small hold delay mitigate it. A click-pickup → click-place
fallback should be tested too (some TFT builds support it and it's far more robust than
a drag).

**Board grid on different deck sizes?** The board is **4 rows × 7 cols = 28 hexes**.
- **XL (8×4=32):** a real 7×4 grid fits with a control column (Back/Cancel + selected-
  unit indicator).
- **15-key (5×3):** can't show 28 hexes. Use **zones** (front/mid/back × left/centre/
  right) or a 7-wide × 2-row (front/back) reduced grid that maps to the most-used hexes.
- **Mini (6):** not viable for placement — omit board mode on Mini.

**Calibrating board tiles:** extend the existing calibration vocabulary with
`Board r1c1`…`Board r4c7` (28 slot names) and the user calibrates each hex centre once
with the Calibrate action. It's a one-time chore; a later "guided board calibration"
helper could walk through the 28 hexes automatically.

**Cancel/back button?** Yes — mandatory. The Board page always has a **Back/Cancel** key
that returns without placing. A press of an empty hex or a timeout also cancels.

**Avoiding the wrong unit:** single-select model with a **visible "selected unit"
indicator** (the chosen bench key highlights, and the Board page shows the unit's art),
explicit hex tap required, and an always-present cancel. No implicit "last tapped unit."

**Safe first version (manual calibration):**
1. Add `LeftDown()`/`LeftUp()` to `Native`; add a calibrated **drag** helper
   (`DragCalibrated(fromSlot, toSlot)`).
2. New action **Deploy Bench Slot** (or a "deploy mode" toggle on existing bench keys):
   tap selects that bench unit and switches to the Board page.
3. New action **Board Tile** (PI sets `r,c`): on tap, drag selected-bench → this tile,
   then switch back. Back/Cancel key included.
4. Ship for **XL only** first (full grid). 15-key zones and Mini-skip come later.
5. Validate drag reliability in-game before expanding; keep the pickup-click-place
   fallback ready.

---

## C. Multiple Stream Deck sizes

**Per-device profiles or user-built?** Both: **expose all actions** (already done — every
TFTDeck action is draggable) *and* **ship a few curated profiles** users can import. Most
users want a good default; power users rebuild.

**Auto-generate profiles?** No clean runtime API for that — Stream Deck profiles are
static files. The practical answer is **bundled `.streamDeckProfile` files per device
size**, offered for import. (The plugin *can* programmatically switch to a bundled
profile, which is what Mode keys in section A would use.)

**Pages/folders for small devices:** use **folders/pages = modes**. A small deck shows
one mode at a time with a "next mode" key to cycle. Keep destructive macros (reroll/buy)
on a dedicated page so they're never a mis-tap away from board placement.

**Recommended layouts**

- **Stream Deck XL (32):** the full experience — row of 5 live shop + Buy XP/Reroll/Lock;
  row of 9 bench; a stats cluster (gold/stage/streak); Sell + Mode keys; room for the
  board grid on its own page.
- **Standard 15-key (5×3):** *shop-first single page* —
  `[Shop1..Shop5]` / `[BuyXP][Reroll][Lock][Gold][Stage]` / `[Bench-folder][Sell][Scout-folder][Streak][Mode]`.
  Bench and board live in folders to keep the main page glanceable.
- **Mini (6):** *info dashboard, no placement* — `[Gold][Stage][Streak]` /
  `[Shop-highlight][BuyXP][Reroll]`. (A single "Shop-highlight" key could cycle/just
  show the most relevant shop slot.) The goal on Mini is "useful glance + 1–2 macros,"
  not a control surface.

**Keeping small decks pleasant:** don't shrink the XL layout onto a Mini — *redesign* for
the key count. Prioritise glanceable info (gold/stage/owned-glow shop) over macros;
push everything else into folders; never put board placement on <15 keys.

---

## D. Stream Deck Plus dials

**Input events:** SD+ encoders provide **`dialRotate`** (tick delta ±), **`dialDown`/
`dialUp`** (press), and **`touchTap`** on the LCD strip. StreamDeck-Tools v6 exposes
these via an **Encoder** action type (distinct from Keypad). So yes — the plugin can
react to rotation, press, and touch, and can draw to the dial's LCD.

**What feels natural (non-destructive, info-led):**
- **Scout dial** — rotate to cycle scouting targets (the 7 other players, read from
  `roster`/`round_outcome` names); press to view that player's board via a calibrated
  scout click. LCD shows the target's name + HP. *Best first dial feature.*
- **Mode dial** — rotate to scroll modes (Shop/Bench/Board/Scout/Info); press to enter.
  Pairs perfectly with section A. LCD shows the current mode + phase.
- **Selected-slot dial** — rotate to move a highlight across shop/bench slots; press to
  act. *Guarded:* a buy on press is acceptable only because it's a deliberate single
  press, but it should be opt-in.

**Dangerous / annoying on a dial:** anything that **rerolls/buys/sells on *rotation***.
Spinning a dial fires many ticks; mapping reroll/buy-XP to rotate would burn gold
instantly. Those belong on keys, not dial rotation. Dial *press* with a clear single
action is okay; dial *rotate* must stay non-destructive (navigation/selection only).

**Optional?** Yes — dials are SD+ only and should be entirely opt-in; the keypad
experience must never depend on them.

**Proposed dial layout (SD+ has 4 dials + LCD strip):**

```
Dial 1  Mode      rotate = scroll Shop/Bench/Board/Scout/Info   press = enter mode
Dial 2  Scout     rotate = cycle players                        press = view their board (calibrated)
Dial 3  Slot      rotate = move shop/bench highlight            press = buy/select (opt-in, guarded)
Dial 4  Utility   rotate = system volume (or overlay opacity)   press = mute / toggle overlay
LCD strip         shows: gold • stage • streak • current mode/scout target
```

**Best first useful dial feature:** **Dial 2 — Scout.** It's genuinely useful (fast
opponent scouting mid-planning), purely informational on rotate, and shows real value on
the LCD — the opposite of a gimmick. Build that one first; add Mode (Dial 1) next.

---

## Suggested build order (low-risk first)

1. **Mode keys + Phase indicator** (A, smallest version) — unlocks pages for everything else.
2. **Scout dial** (D) — high value, non-destructive, SD+ only.
3. **Bench→board deploy on XL** (B) — biggest UX win, needs `Native` drag + 28 calibrations; gate behind testing.
4. **Curated profiles for XL / 15-key / Mini** (C).
5. **Optional auto-follow phase switching** (A) — only after Mode keys are proven.

Each is independently shippable and none requires OCR, screen capture, memory reading,
or anything outside GEP + manual calibration.
