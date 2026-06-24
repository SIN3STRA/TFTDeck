using System.Diagnostics;
using BarRaider.SdTools;
using Newtonsoft.Json.Linq;
using TftDeck.Bridge;

namespace TftDeck
{
    /// <summary>
    /// CALIBRATE: on key press, read the current cursor position (GetCursorPos) and
    /// store it as {set, slot} -> {x, y} in GLOBAL settings, shared with every key.
    /// The key shows the matching slot art (recoloured for calibration) + the recorded
    /// coords, so "Calibrate Bench 1" looks like a tinted Bench 1 with its coords.
    /// </summary>
    [PluginActionId("com.yourname.tftdeck.calibrate")]
    public class CalibrateAction : TftActionBase
    {
        public CalibrateAction(ISDConnection connection, InitialPayload payload)
            : base(connection, payload)
        {
            RefreshTitle();
        }

        public override void KeyPressed(KeyPayload payload)
        {
            var sw = Stopwatch.StartNew();
            Logger.Instance.LogMessage(TracingLevel.INFO, $"[Calibrate] KeyPressed received, slot={SlotName}");

            string set = EffectiveSet();
            if (string.IsNullOrEmpty(SlotName))
            {
                _ = Connection.ShowAlert();
                return;
            }

            if (!Native.GetCursor(out int x, out int y))
            {
                _ = Connection.ShowAlert();
                return;
            }
            Logger.Instance.LogMessage(TracingLevel.DEBUG,
                $"[Calibrate] cursor read at {sw.ElapsedMilliseconds}ms: ({x},{y}) set={set}");

            // Update the store, then refresh THIS key's own image FIRST -- before telling
            // every other key on the page to redraw. Stream Deck paints image updates
            // roughly in the order we send them, so without this the just-pressed key's
            // own feedback could sit behind 20+ keys' worth of redraws nobody asked to see
            // updated right now.
            JObject updated = GlobalStore.WithCoord(set, SlotName, x, y);
            GlobalStore.SetRawLocal(updated);
            RefreshTitle();
            Logger.Instance.LogMessage(TracingLevel.DEBUG,
                $"[Calibrate] self RefreshTitle done at {sw.ElapsedMilliseconds}ms");
            GlobalStore.NotifyOthers();
            Logger.Instance.LogMessage(TracingLevel.DEBUG,
                $"[Calibrate] NotifyOthers done at {sw.ElapsedMilliseconds}ms");
            _ = Connection.SetGlobalSettingsAsync(updated, true);
            Logger.Instance.LogMessage(TracingLevel.INFO,
                $"[Calibrate] KeyPressed handler returning at {sw.ElapsedMilliseconds}ms (persist fired, not awaited)");
        }

        protected override void RefreshTitle()
        {
            // Show the user's own recorded coord (not the shipped defaults) so the key
            // reflects what they've actually calibrated.
            var coord = GlobalStore.GetUserCoord(EffectiveSet(), SlotName);
            _ = Connection.SetImageAsync(KeyImages.CalibrateDataUri(SlotName, coord));
            _ = Connection.SetTitleAsync("");
        }
    }
}
