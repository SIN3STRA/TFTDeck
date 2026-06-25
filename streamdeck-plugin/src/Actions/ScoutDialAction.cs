using BarRaider.SdTools;
using BarRaider.SdTools.Events;
using BarRaider.SdTools.Payloads;
using Newtonsoft.Json.Linq;

namespace TftDeck.Actions
{
    /// <summary>
    /// SCOUT DIAL — Stream Deck+ only. Rotate to cycle opponents the same way TFT's own
    /// UI describes it ("Scout Player clockwise/counterclockwise" in Settings > Hotkeys),
    /// press to jump back to your own board ("Center camera on Tactician"). Pure
    /// calibrated-input hotkeys, same mechanism as Buy XP/Reroll/Sell — no GEP, no
    /// automation beyond one key send per physical turn/click.
    /// </summary>
    [PluginActionId("com.yourname.tftdeck.scoutdial")]
    public class ScoutDialAction : EncoderBase
    {
        private byte _cwKey, _ccwKey, _pressKey;

        public ScoutDialAction(ISDConnection connection, InitialPayload payload)
            : base(connection, payload)
        {
            LoadSettings(payload?.Settings);
            _ = Connection.SetFeedbackAsync(new JObject { ["title"] = "SCOUT" });
        }

        private void LoadSettings(JObject s)
        {
            string cw = (string)s?["cwKey"]; if (string.IsNullOrEmpty(cw)) cw = "I";
            string ccw = (string)s?["ccwKey"]; if (string.IsNullOrEmpty(ccw)) ccw = "3";
            string press = (string)s?["pressKey"]; if (string.IsNullOrEmpty(press)) press = "2";
            _cwKey = Native.CharToVk(cw);
            _ccwKey = Native.CharToVk(ccw);
            _pressKey = Native.CharToVk(press);
        }

        public override void DialRotate(DialRotatePayload payload)
        {
            // Ticks > 0 is counter-clockwise on this hardware (confirmed by testing --
            // the opposite of what the SDK docs implied), so this is intentionally
            // inverted from the "obvious" mapping.
            Native.SendKey(payload.Ticks > 0 ? _ccwKey : _cwKey);
        }

        public override void DialDown(DialPayload payload)
        {
            Native.SendKey(_pressKey);
        }

        public override void DialUp(DialPayload payload) { }
        public override void TouchPress(TouchpadPressPayload payload) { }
        public override void OnTick() { }

        public override void ReceivedSettings(ReceivedSettingsPayload payload)
        {
            LoadSettings(payload?.Settings);
        }

        public override void ReceivedGlobalSettings(ReceivedGlobalSettingsPayload payload) { }
        public override void Dispose() { }
    }
}
