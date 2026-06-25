using BarRaider.SdTools;
using BarRaider.SdTools.Events;
using BarRaider.SdTools.Payloads;
using Newtonsoft.Json.Linq;
using TftDeck.Bridge;

namespace TftDeck.Actions
{
    /// <summary>
    /// RECAP DIAL — Stream Deck+ only. Rotate to cycle the combat recap tabs (TFT's own
    /// "Cycle Recap Tabs", default backtick), press to open/close the recap overlay
    /// ("Toggle Recap", default Tab). Same calibrated-hotkey mechanism as Scout Dial --
    /// one physical turn or click sends exactly one key, no automation.
    ///
    /// There's no GEP feed for which tab is actually showing, so the touchscreen art
    /// (Damage Dealt / Damage Taken / Healing) is just OUR OWN best-guess counter,
    /// advanced every time we send the cycle key -- same trust model as everything else
    /// that has no live data. It'll drift if the tab is ever changed some other way
    /// while we're not watching.
    /// </summary>
    [PluginActionId("com.yourname.tftdeck.recapdial")]
    public class RecapDialAction : EncoderBase
    {
        private static readonly string[] TabNames = { "DAMAGE DEALT", "DAMAGE TAKEN", "HEALING" };
        private static readonly string[] TabBgKeys = { "dmgdealt_bg", "dmgtaken_bg", "healing_bg" };

        private byte _cycleKey, _toggleKey;
        private int _tabIndex;

        public RecapDialAction(ISDConnection connection, InitialPayload payload)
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
            string cycle = (string)s?["cycleKey"]; if (string.IsNullOrEmpty(cycle)) cycle = "`";
            string toggle = (string)s?["toggleKey"]; if (string.IsNullOrEmpty(toggle)) toggle = "Tab";
            _cycleKey = Native.CharToVk(cycle);
            _toggleKey = Native.CharToVk(toggle);
            Logger.Instance.LogMessage(TracingLevel.DEBUG,
                $"[RecapDial] LoadSettings cycleKey='{cycle}'->{_cycleKey} toggleKey='{toggle}'->{_toggleKey}");
        }

        private void RefreshFeedback()
        {
            var feedback = new JObject { ["title"] = TabNames[_tabIndex] };
            var bg = KeyImages.RawBgDataUri(TabBgKeys[_tabIndex]);
            Logger.Instance.LogMessage(TracingLevel.DEBUG,
                $"[RecapDial] RefreshFeedback tab={TabNames[_tabIndex]} bgFound={bg != null}");
            if (bg != null) feedback["background"] = bg;
            _ = Connection.SetFeedbackAsync(feedback);
        }

        public override void DialRotate(DialRotatePayload payload)
        {
            // TFT only has a single forward "cycle" key, no reverse -- either turn
            // direction sends it, and our own tracked tab always advances forward too.
            Logger.Instance.LogMessage(TracingLevel.INFO,
                $"[RecapDial] DialRotate ticks={payload.Ticks} sending vk={_cycleKey}");
            Native.SendKey(_cycleKey);
            _tabIndex = (_tabIndex + 1) % TabNames.Length;
            RefreshFeedback();
        }

        public override void DialDown(DialPayload payload)
        {
            Native.SendKey(_toggleKey);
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
