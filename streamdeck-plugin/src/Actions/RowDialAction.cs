using BarRaider.SdTools;
using BarRaider.SdTools.Events;
using BarRaider.SdTools.Payloads;
using Newtonsoft.Json.Linq;
using TftDeck.Bridge;

namespace TftDeck.Actions
{
    /// <summary>
    /// ROW DIAL — Stream Deck+ only. Covers one of TFT's 4 board rows (7 columns each).
    /// Rotate to scrub across the row; press to pick up whatever's at the current
    /// column (if nothing's held) or drop the held unit there (if something is). With
    /// nothing held, rotating just hovers the cursor -- no mouse button, nothing
    /// committed. With something held, rotating performs a real live drag: the unit
    /// follows the cursor across the row as you turn, same as dragging it by hand,
    /// just driven by the dial instead. See Deploy.RotateRowAsync/RowPressAsync for the
    /// actual mechanics. One physical action (a tick, a click) is always exactly one
    /// input -- no automation.
    /// </summary>
    [PluginActionId("com.yourname.tftdeck.rowdial")]
    public class RowDialAction : EncoderBase
    {
        private int _row = 1;          // 1..4
        private string _coordSet = "(active)";

        public RowDialAction(ISDConnection connection, InitialPayload payload)
            : base(connection, payload)
        {
            // Uses the built-in $X1 layout (same as Scout, which works) and overrides
            // its "background" via setFeedback at runtime -- a custom layout file
            // proved unreliable to activate, so this sidesteps that entirely.
            LoadSettings(payload?.Settings);
            RefreshFeedback();
        }

        private void LoadSettings(JObject s)
        {
            if (s?["row"] != null && int.TryParse((string)s["row"], out int r) && r >= 1 && r <= 4) _row = r;
            var cs = (string)s?["coordSet"];
            if (!string.IsNullOrEmpty(cs)) _coordSet = cs;
        }

        private string EffectiveSet()
        {
            var c = _coordSet?.Trim();
            return (string.IsNullOrEmpty(c) || c == "(active)") ? GlobalStore.ActiveSet : c;
        }

        private void RefreshFeedback(int? col = null)
        {
            string text = col.HasValue ? $"ROW {_row} COL {col.Value}" : $"ROW {_row}";
            var feedback = new JObject { ["title"] = text };
            var bg = KeyImages.RawBgDataUri($"row{_row}_bg");
            Logger.Instance.LogMessage(TracingLevel.DEBUG,
                $"[RowDial] RefreshFeedback row={_row} bgFound={bg != null} bgLen={bg?.Length ?? 0}");
            if (bg != null) feedback["background"] = bg;
            _ = Connection.SetFeedbackAsync(feedback);
        }

        public override async void DialRotate(DialRotatePayload payload)
        {
            // Reverted: this was flipped speculatively alongside the Scout fix, on the
            // unconfirmed assumption both dials needed the same correction. That broke
            // a direction that was apparently fine before -- back to the original
            // mapping (Ticks > 0 = right/+1).
            int col = await Deploy.RotateRowAsync(EffectiveSet(), _row, payload.Ticks > 0 ? 1 : -1);
            RefreshFeedback(col);
        }

        public override async void DialDown(DialPayload payload)
        {
            await Deploy.RowPressAsync(EffectiveSet(), _row);
        }

        public override void DialUp(DialPayload payload) { }
        public override void TouchPress(TouchpadPressPayload payload) { }
        public override void OnTick() { }

        public override void ReceivedSettings(ReceivedSettingsPayload payload)
        {
            LoadSettings(payload?.Settings);
            RefreshFeedback();
        }

        public override void ReceivedGlobalSettings(ReceivedGlobalSettingsPayload payload) { }
        public override void Dispose() { }
    }
}
