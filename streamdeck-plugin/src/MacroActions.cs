using System.Drawing;
using System.Threading.Tasks;
using BarRaider.SdTools;
using Newtonsoft.Json.Linq;
using TftDeck.Bridge;

namespace TftDeck
{
    /// <summary>
    /// Shared base for the macro buttons — draws a labeled glyph that matches the
    /// plugin's other keys. No success ticks anywhere (pressing acts silently).
    /// Two concrete kinds:
    ///   - HotkeyMacroAction sends an in-game KEYBOARD hotkey (Buy XP / Reroll / Sell),
    ///   - ClickMacroAction clicks a CALIBRATED position (Lock / Open Team Planner).
    /// </summary>
    public abstract class MacroButtonAction : TftActionBase
    {
        protected MacroButtonAction(ISDConnection connection, InitialPayload payload)
            : base(connection, payload)
        {
            RefreshTitle(); // draw the glyph + label
        }

        protected abstract string Caption();
        protected abstract string GlyphKind();   // chevron|refresh|lock|coin|planner
        protected abstract Color Accent();
        protected abstract string BgName();       // custom art in bg\<name>.png, if present

        protected override void RefreshTitle()
        {
            // Prefer the custom button art; fall back to the drawn glyph+label.
            var img = KeyImages.HasBg(BgName())
                ? KeyImages.BgDataUri(BgName())
                : KeyImages.MacroDataUri(Caption(), GlyphKind(), Accent());
            _ = Connection.SetImageAsync(img);
            _ = Connection.SetTitleAsync("");
        }
    }

    /// <summary>
    /// Macro that CLICKS a calibrated position (Lock has no default in-game key; Team
    /// Planner is opened by clicking its button). Calibrate the matching slot name once
    /// with the Calibrate action. Silent press; ShowAlert only if not calibrated.
    /// </summary>
    public abstract class ClickMacroAction : MacroButtonAction
    {
        private int _clickDelayMs = 30;

        protected ClickMacroAction(ISDConnection c, InitialPayload p) : base(c, p) { }

        protected abstract string TargetSlot();

        protected override void OnSettingsLoaded(JObject settings)
        {
            if (settings?["clickDelayMs"] != null &&
                int.TryParse((string)settings["clickDelayMs"], out int ms) && ms >= 0)
                _clickDelayMs = ms;
        }

        public override async void KeyPressed(KeyPayload payload)
        {
            var coord = GlobalStore.GetCoord(EffectiveSet(), TargetSlot());
            if (!coord.HasValue)
            {
                await Connection.ShowAlert(); // genuine failure: not calibrated
                return;
            }
            Native.MoveCursor(coord.Value.x, coord.Value.y);
            if (_clickDelayMs > 0) await Task.Delay(_clickDelayMs);
            Native.LeftClick();
        }
    }

    /// <summary>
    /// Macro that sends an in-game KEYBOARD hotkey. Defaults to TFT's default bind, and
    /// the user can override the key in the PI if they rebound it in-game. Sends to the
    /// focused window — make sure the game has focus. Silent press.
    /// </summary>
    public abstract class HotkeyMacroAction : MacroButtonAction
    {
        private string _key; // user override; null => use DefaultKey()

        protected HotkeyMacroAction(ISDConnection c, InitialPayload p) : base(c, p) { }

        protected abstract string DefaultKey(); // TFT default, e.g. "f"

        protected override void OnSettingsLoaded(JObject settings)
        {
            var h = (string)settings?["hotkey"];
            _key = string.IsNullOrWhiteSpace(h) ? null : h.Trim();
        }

        public override void KeyPressed(KeyPayload payload)
        {
            var key = string.IsNullOrWhiteSpace(_key) ? DefaultKey() : _key;
            Native.SendKey(Native.CharToVk(key)); // CharToVk returns 0 (no-op) if unsupported
            // FUTURE: support named keys (Space/Enter) and modifiers here if needed.
        }
    }

    // ---- Hotkey buttons (TFT defaults: Reroll=D, Buy XP=F, Sell=E) ----

    [PluginActionId("com.yourname.tftdeck.buyxp")]
    public class BuyXpAction : HotkeyMacroAction
    {
        public BuyXpAction(ISDConnection c, InitialPayload p) : base(c, p) { }
        protected override string DefaultKey() => "f";
        protected override string Caption() => "BUY XP";
        protected override string GlyphKind() => "chevron";
        protected override Color Accent() => Color.FromArgb(80, 210, 120); // green
        protected override string BgName() => "buyxp";
    }

    [PluginActionId("com.yourname.tftdeck.reroll")]
    public class RerollShopAction : HotkeyMacroAction
    {
        public RerollShopAction(ISDConnection c, InitialPayload p) : base(c, p) { }
        protected override string DefaultKey() => "d";
        protected override string Caption() => "REROLL";
        protected override string GlyphKind() => "refresh";
        protected override Color Accent() => Color.FromArgb(80, 210, 120); // green
        protected override string BgName() => "reroll";
    }

    [PluginActionId("com.yourname.tftdeck.sell")]
    public class SellAction : HotkeyMacroAction
    {
        public SellAction(ISDConnection c, InitialPayload p) : base(c, p) { }
        protected override string DefaultKey() => "e"; // sells the unit under the cursor
        protected override string Caption() => "SELL";
        protected override string GlyphKind() => "coin";
        protected override Color Accent() => Color.FromArgb(165, 173, 185); // muted grey
        protected override string BgName() => "sell";
    }

    [PluginActionId("com.yourname.tftdeck.deploy")]
    public class DeployAction : HotkeyMacroAction
    {
        public DeployAction(ISDConnection c, InitialPayload p) : base(c, p) { }
        protected override string DefaultKey() => "w"; // moves the unit under the cursor board<->bench
        protected override string Caption() => "DEPLOY";
        protected override string GlyphKind() => "deploy";
        protected override Color Accent() => Color.FromArgb(75, 150, 235); // blue
        protected override string BgName() => "deploy"; // custom art optional (bg\deploy.png)
    }

    // ---- Click buttons (calibrated positions) ----

    [PluginActionId("com.yourname.tftdeck.lockshop")]
    public class LockShopAction : ClickMacroAction
    {
        // Local lock state. The shop starts UNLOCKED, so we begin on the unlocked art and
        // flip on each press. This is a best-effort visual toggle only.
        // GAME-SYNC (future): if GEP exposes a shop-lock flag (likely under the `store`
        // feature), add it to the bridge snapshot and drive _locked from it so an in-game
        // lock/unlock updates the key too. Needs Overwolf access to verify the field first.
        private bool _locked;

        public LockShopAction(ISDConnection c, InitialPayload p) : base(c, p) { }
        protected override string TargetSlot() => "Lock";
        protected override string Caption() => "LOCK";
        protected override string GlyphKind() => "lock";
        protected override Color Accent() => Color.FromArgb(242, 200, 74); // gold
        protected override string BgName() => _locked ? "lock_locked" : "lock_unlocked";

        public override void KeyPressed(KeyPayload payload)
        {
            base.KeyPressed(payload); // click the calibrated lock button
            _locked = !_locked;       // flip the local state
            RefreshTitle();           // swap to the other lock art
        }
    }

    [PluginActionId("com.yourname.tftdeck.teamplanner")]
    public class TeamPlannerAction : ClickMacroAction
    {
        public TeamPlannerAction(ISDConnection c, InitialPayload p) : base(c, p) { }
        protected override string TargetSlot() => "Team Planner";
        protected override string Caption() => "PLANNER";
        protected override string GlyphKind() => "planner";
        protected override Color Accent() => Color.FromArgb(63, 193, 201); // teal
        protected override string BgName() => "planner";
    }
}
