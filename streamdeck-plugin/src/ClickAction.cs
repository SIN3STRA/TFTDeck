using System.Threading.Tasks;
using BarRaider.SdTools;
using Newtonsoft.Json.Linq;

namespace TftDeck
{
    /// <summary>
    /// CLICK ("buy") action: on key press, look up {set, slot} in global settings,
    /// move the cursor there (SetCursorPos), wait a short configurable delay, then
    /// left-click (SendInput). If the slot is not calibrated, show "not set" and do
    /// nothing else.
    ///
    /// The coordinate set is resolved as:
    ///   - coordSet == "(active)" (or empty) -> use the active set chosen by Set Selector
    ///   - coordSet == "1080p"/"1440p"/...   -> pin this key to that explicit set
    /// </summary>
    [PluginActionId("com.yourname.tftdeck.click")]
    public class ClickAction : TftActionBase
    {
        private int _clickDelayMs = 30; // default 30ms between move and click

        public ClickAction(ISDConnection connection, InitialPayload payload)
            : base(connection, payload)
        {
            RefreshTitle();
        }

        protected override void OnSettingsLoaded(JObject settings)
        {
            if (settings?["clickDelayMs"] != null &&
                int.TryParse((string)settings["clickDelayMs"], out int ms) && ms >= 0)
            {
                _clickDelayMs = ms;
            }
        }

        public override async void KeyPressed(KeyPayload payload)
        {
            string set = EffectiveSet();
            var coord = GlobalStore.GetCoord(set, SlotName);
            if (!coord.HasValue)
            {
                // Not calibrated yet: show state and do nothing (scope guard).
                await Connection.SetTitleAsync($"{SlotName}\nnot set", null);
                await Connection.ShowAlert();
                return;
            }

            // Exactly one cursor move + one click. No loops, no automation.
            // Acts silently — no ShowOk() success tick.
            Native.MoveCursor(coord.Value.x, coord.Value.y);
            if (_clickDelayMs > 0) await Task.Delay(_clickDelayMs);
            Native.LeftClick();
        }

        protected override void RefreshTitle()
        {
            string set = EffectiveSet();
            var coord = GlobalStore.GetCoord(set, SlotName);
            string slot = string.IsNullOrEmpty(SlotName) ? "(no slot)" : SlotName;
            string value = coord.HasValue ? $"{coord.Value.x},{coord.Value.y}" : "not set";
            Connection.SetTitleAsync($"{slot}\n{value}", null);
        }
    }
}
