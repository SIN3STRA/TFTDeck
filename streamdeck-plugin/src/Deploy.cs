using System;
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
    }
}
