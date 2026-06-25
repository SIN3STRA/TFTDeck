using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using BarRaider.SdTools;

namespace TftDeck
{
    /// <summary>
    /// Shared, transient state + mechanics for bench&lt;-&gt;board movement.
    ///
    /// Flow: any bench OR board-hex key SELECTS its slot by name (sets SelectedSlotName);
    /// pressing a DIFFERENT bench or hex key then moves whatever's there to that slot and
    /// clears the selection. Symmetric: bench->bench (reorganize), bench->hex (deploy),
    /// hex->bench (retrieve), hex->hex (swap/reposition) all go through the same
    /// select-then-place pair. Pure calibrated input — no GEP, no automation beyond one
    /// human-driven move per press. There is no live board feed (GEP is parked), so hex
    /// "pick up" can't verify a unit is actually there; like the bench when disconnected,
    /// the user is trusted to know what they're grabbing.
    /// </summary>
    internal static class Deploy
    {
        /// <summary>The slot name ("Bench 3", "Tank 2", "Carry 4", ...) currently picked
        /// up, or null.</summary>
        public static string SelectedSlotName { get; private set; }

        /// <summary>Raised when the selection changes (keys re-render their highlight).</summary>
        public static event Action Changed;

        public static void Select(string slotName)
        {
            Logger.Instance.LogMessage(TracingLevel.INFO, $"[Deploy] Select({slotName})");
            SelectedSlotName = slotName;
            Raise();
        }

        public static void Clear()
        {
            if (SelectedSlotName == null) return;
            Logger.Instance.LogMessage(TracingLevel.INFO, $"[Deploy] Clear() (was {SelectedSlotName})");
            SelectedSlotName = null;
            Raise();
        }

        private static void Raise()
        {
            try { Changed?.Invoke(); } catch { /* a handler threw; ignore */ }
        }

        // ---- Placement -----------------------------------------------------------
        // TFT's bench/board UI only responds to an actual held drag -- a bare click at
        // the source then a bare click at the destination does not pick anything up (we
        // tried; it just fires two unrelated clicks). So this is drag-only: mouse-down on
        // the selected slot, move to the target in steps, mouse-up.

        // Only one physical drag (LeftDown -> moves -> LeftUp) may be in flight at a
        // time. Without this, spamming bench keys faster than a drag's ~270ms runtime
        // starts a SECOND DragAsync while the first is still mid-sequence -- two
        // concurrent SendInput mouse-down/move/up streams racing each other, which can
        // leave the game (or Windows' input queue) seeing a stuck button or a garbled
        // drag. Queueing (not rejecting) means every press still executes, just in order.
        private static readonly SemaphoreSlim _dragGate = new SemaphoreSlim(1, 1);

        /// <summary>
        /// Move whatever's at the SELECTED slot onto the given calibrated slot, using the
        /// resolved coordinate set. Clears the selection on success. Returns false (and
        /// leaves the selection) if nothing is selected or a point isn't calibrated.
        /// </summary>
        public static async Task<bool> PlaceAsync(string set, string toSlot)
        {
            var sw = Stopwatch.StartNew();
            var from = SelectedSlotName;
            Logger.Instance.LogMessage(TracingLevel.INFO, $"[Deploy] PlaceAsync from={from} to={toSlot} set={set}");
            if (from == null) return false;

            if (_liveDragActive)
            {
                // A row dial already has the mouse down mid-drag. Any OTHER placement
                // target (this bench/hex press) wins outright: redirect the in-flight
                // drag straight here instead of waiting for that dial's own press --
                // waiting would block on the gate it's holding, and even after release
                // the unit would no longer be at its original position, so a fresh
                // DragAsync from "from" would drag from the wrong place.
                await FinishLiveDragAtAsync(set, toSlot);
                Logger.Instance.LogMessage(TracingLevel.INFO,
                    $"[Deploy] live drag redirected to {toSlot} at {sw.ElapsedMilliseconds}ms");
                return true;
            }

            var fromCoord = GlobalStore.GetCoord(set, from);
            var toCoord = GlobalStore.GetCoord(set, toSlot);
            if (!fromCoord.HasValue || !toCoord.HasValue)
            {
                Logger.Instance.LogMessage(TracingLevel.WARN,
                    $"[Deploy] PlaceAsync aborted -- uncalibrated (fromCoord={fromCoord}, toCoord={toCoord})");
                return false;
            }
            Logger.Instance.LogMessage(TracingLevel.DEBUG,
                $"[Deploy] coords resolved at {sw.ElapsedMilliseconds}ms: {fromCoord} -> {toCoord}");

            await _dragGate.WaitAsync();
            try
            {
                Logger.Instance.LogMessage(TracingLevel.DEBUG,
                    $"[Deploy] drag gate acquired at {sw.ElapsedMilliseconds}ms");
                await DragAsync(fromCoord.Value, toCoord.Value);
            }
            finally
            {
                _dragGate.Release();
            }
            Logger.Instance.LogMessage(TracingLevel.INFO,
                $"[Deploy] drag finished at {sw.ElapsedMilliseconds}ms");

            Clear();
            return true;
        }

        /// <summary>Finish an in-flight live drag at a specific calibrated slot: move
        /// there, release the mouse, and clear all drag/selection state. Used both by a
        /// row dial's own press and by any other action redirecting someone else's
        /// live drag to itself.</summary>
        private static async Task FinishLiveDragAtAsync(string set, string toSlot)
        {
            var toCoord = GlobalStore.GetCoord(set, toSlot);
            if (toCoord.HasValue)
            {
                Native.MoveCursor(toCoord.Value.x, toCoord.Value.y);
                await Task.Delay(40); // tiny settle so the game registers the final hover
            }
            Native.LeftUp();
            _liveDragActive = false;
            _dragGate.Release();
            Clear();
        }

        private static async Task DragAsync((int x, int y) a, (int x, int y) b)
        {
            Native.MoveCursor(a.x, a.y);
            await Task.Delay(25);
            Native.LeftDown();
            await Task.Delay(60);

            const int steps = 6; // move in increments so the game registers the drag
            for (int i = 1; i <= steps; i++)
            {
                int x = a.x + (b.x - a.x) * i / steps;
                int y = a.y + (b.y - a.y) * i / steps;
                Native.MoveCursor(x, y);
                await Task.Delay(20);
            }

            Native.MoveCursor(b.x, b.y);
            await Task.Delay(60);
            Native.LeftUp();
        }

        // ---- Row dial placement ---------------------------------------------------
        // A row dial covers one of TFT's 4 board rows (7 columns each, see
        // GlobalStore.RowColumns). With nothing held, rotating just hovers the cursor
        // across that row -- no mouse button, nothing committed, but TFT's own hover
        // highlight shows you what you're pointing at. With something held, rotating
        // CONTINUES a real drag: the first tick opens it (mouse-down at the held
        // item's position, holding the SAME _dragGate as PlaceAsync so a row-drag and
        // a bench/hex tap can never run mouse operations at the same time), every tick
        // after that just moves the cursor across the row, and pressing drops it there.

        private static readonly Dictionary<int, int> _rowColumn = new Dictionary<int, int>();
        private static bool _liveDragActive;
        private static int _liveDragRow;

        /// <summary>True while a row dial is mid-drag (mouse button physically down).</summary>
        public static bool LiveDragActive => _liveDragActive;

        private static int CurrentColumn(int row)
        {
            if (!_rowColumn.TryGetValue(row, out int col))
            {
                col = (GlobalStore.RowColumns + 1) / 2; // start roughly centered
                _rowColumn[row] = col;
            }
            return col;
        }

        /// <summary>Row dial rotated by one tick. direction is +1 (clockwise) or -1.
        /// Returns the row's current column after the move, for the caller's feedback
        /// display.</summary>
        public static async Task<int> RotateRowAsync(string set, int row, int direction)
        {
            // Handing off a live drag to a different row should feel like sliding
            // straight across -- land at the SAME column it was just at, not wherever
            // that row's dial happened to be left from last time. Only applies mid-drag;
            // independently hovering different rows with nothing held is unaffected.
            bool isHandoff = _liveDragActive && SelectedSlotName != null && row != _liveDragRow;

            int col = isHandoff
                ? CurrentColumn(_liveDragRow)
                : Math.Clamp(CurrentColumn(row) + direction, 1, GlobalStore.RowColumns);
            _rowColumn[row] = col;

            var pos = GlobalStore.GetRowColumnCoord(set, row, col, GlobalStore.RowColumns);
            if (!pos.HasValue) return col;

            if (SelectedSlotName == null)
            {
                // Nothing held -- just hover so TFT's own highlight previews the target.
                Native.MoveCursor(pos.Value.x, pos.Value.y);
                return col;
            }

            if (!_liveDragActive)
            {
                var startCoord = GlobalStore.GetCoord(set, SelectedSlotName);
                if (!startCoord.HasValue) return col;
                await _dragGate.WaitAsync();
                _liveDragActive = true;
                _liveDragRow = row;
                Native.MoveCursor(startCoord.Value.x, startCoord.Value.y);
                await Task.Delay(25);
                Native.LeftDown();
                await Task.Delay(60);
                Logger.Instance.LogMessage(TracingLevel.INFO,
                    $"[Deploy] live drag started on row {row} from {SelectedSlotName}");
            }
            else if (isHandoff)
            {
                // A different row dial just started turning mid-drag -- hand the drag
                // over to it (already landed at the carried-over column above) instead
                // of ignoring the tick. No need to drop and re-pick up just because you
                // grabbed the wrong row's dial first.
                Logger.Instance.LogMessage(TracingLevel.INFO,
                    $"[Deploy] live drag handed off from row {_liveDragRow} to row {row} at col {col}");
                _liveDragRow = row;
            }

            Native.MoveCursor(pos.Value.x, pos.Value.y);
            return col;
        }

        /// <summary>Row dial pressed.</summary>
        public static async Task RowPressAsync(string set, int row)
        {
            if (SelectedSlotName == null)
            {
                // Nothing held -- pick up whatever's at this row's current column.
                Select($"Row {row} Col {CurrentColumn(row)}");
                return;
            }

            if (_liveDragActive)
            {
                // Whichever row dial you press always wins, even if a DIFFERENT row
                // opened the drag -- same redirect PlaceAsync gives bench/hex presses.
                await FinishLiveDragAtAsync(set, $"Row {row} Col {CurrentColumn(row)}");
                Logger.Instance.LogMessage(TracingLevel.INFO,
                    $"[Deploy] live drag dropped on row {row} col {CurrentColumn(row)}");
                return;
            }

            // Selected via something else (a bench tap, a fixed hex) and this row was
            // never rotated -- one complete atomic drag straight to its current column,
            // same mechanism the bench/hex actions already use.
            await PlaceAsync(set, $"Row {row} Col {CurrentColumn(row)}");
        }
    }
}
