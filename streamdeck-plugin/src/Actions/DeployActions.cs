using System.Threading.Tasks;
using BarRaider.SdTools;
using Newtonsoft.Json.Linq;
using TftDeck;            // GlobalStore, Native, TftActionBase, Deploy
using TftDeck.Bridge;

namespace TftDeck.Actions
{
    // NOTE: there is no separate "Deploy Bench Slot" action — bench pick-up/move is part
    // of LiveBenchSlotAction (one bench row handles display + pick-up + bench moves +
    // deploy source). Deploy Hex / Selected / Cancel below are the board side.

    /// <summary>
    /// DEPLOY HEX — one board position. PI picks the row (Tank=front / Carry=back) and
    /// column (1-4). Like a bench slot, it's both source AND destination:
    ///   - nothing held    -> tap to pick up FROM this hex (it glows);
    ///   - this hex held   -> tap again to put it down (cancel);
    ///   - another slot held (bench or hex) -> tap to move it here (deploy/swap/reposition).
    /// There's no live board feed to verify a unit is actually on this hex (GEP is
    /// parked) — same trust model as the bench when disconnected.
    /// </summary>
    [PluginActionId("com.yourname.tftdeck.deployhex")]
    public class DeployHexAction : TftActionBase
    {
        private bool _tank = true;   // true = Tank (front), false = Carry (back)
        private int _col = 1;        // 1..4

        public DeployHexAction(ISDConnection connection, InitialPayload payload)
            : base(connection, payload)
        {
            Deploy.Changed += OnDeployChanged;
            RefreshTitle();
        }

        protected override void OnSettingsLoaded(JObject s)
        {
            var row = (string)s?["row"];
            if (row == "tank") _tank = true; else if (row == "carry") _tank = false;
            if (s?["col"] != null && int.TryParse((string)s["col"], out int c) && c >= 1 && c <= 4) _col = c;
        }

        private string TargetSlot() => (_tank ? "Tank " : "Carry ") + _col;
        private void OnDeployChanged() => RefreshTitle();

        public override async void KeyPressed(KeyPayload payload)
        {
            string here = TargetSlot();
            Logger.Instance.LogMessage(TracingLevel.INFO, $"[DeployHex] KeyPressed received, hex={here}");
            var sel = Deploy.SelectedSlotName;

            if (sel == here) { Deploy.Clear(); return; }   // tap the held hex again -> put down

            if (sel != null)                                 // holding another slot -> move it here
            {
                bool ok = await Deploy.PlaceAsync(EffectiveSet(), here);
                if (!ok) await Connection.ShowAlert();
                return;
            }

            Deploy.Select(here); // nothing held -> pick up FROM this hex
        }

        protected override void RefreshTitle()
        {
            bool selected = Deploy.SelectedSlotName == TargetSlot();
            _ = Connection.SetImageAsync(KeyImages.DeployHexKeyDataUri(_tank, _col, selected));
            _ = Connection.SetTitleAsync("");
        }

        public override void Dispose()
        {
            Deploy.Changed -= OnDeployChanged;
            base.Dispose();
        }
    }

    /// <summary>
    /// DEPLOY SELECTED — an indicator showing the champion currently picked up for
    /// deployment (or a "pick a unit" prompt). Display-only.
    /// </summary>
    [PluginActionId("com.yourname.tftdeck.deployselected")]
    public class DeploySelectedAction : LiveActionBase
    {
        public DeploySelectedAction(ISDConnection connection, InitialPayload payload)
            : base(connection, payload)
        {
            Deploy.Changed += OnDeployChanged;
            Invalidate();
        }

        private void OnDeployChanged() => RequestRender();

        public override void ReceivedSettings(ReceivedSettingsPayload payload) { }

        // Parses "Bench 3" -> 3. Null for anything else (a hex name, or nothing selected).
        private static int? BenchSlotNum(string slotName)
        {
            if (slotName == null || !slotName.StartsWith("Bench ")) return null;
            return int.TryParse(slotName.Substring(6), out int n) ? n : null;
        }

        protected override string ComputeToken()
        {
            var sel = Deploy.SelectedSlotName;
            if (sel == null) return "none";
            var benchSlot = BenchSlotNum(sel);
            var name = (benchSlot.HasValue && HasData) ? State.BenchSlot(benchSlot.Value) : null;
            return "sel:" + sel + ":" + (name ?? "?");
        }

        protected override async Task RenderAsync()
        {
            var sel = Deploy.SelectedSlotName;
            if (sel == null)
            {
                await Connection.SetImageAsync(KeyImages.HasBg("pickaunit")
                    ? KeyImages.BgDataUri("pickaunit")
                    : KeyImages.DeployPromptDataUri("PICK A", "UNIT"));
                return;
            }

            var benchSlot = BenchSlotNum(sel);
            if (!benchSlot.HasValue)
            {
                // A board hex is selected -- no live board feed to show real art, just
                // confirm which hex is held.
                await Connection.SetImageAsync(KeyImages.DeployPromptDataUri("FROM", sel.ToUpperInvariant()));
                return;
            }

            var name = HasData ? State.BenchSlot(benchSlot.Value) : null;
            if (name == null)
            {
                await Connection.SetImageAsync(KeyImages.DeployPromptDataUri("BENCH", benchSlot.Value.ToString()));
                return;
            }
            var path = await ChampionArt.GetImagePathAsync(name);
            var cost = await ChampionArt.GetCostAsync(name);
            await Connection.SetImageAsync(
                KeyImages.ChampionDataUri(path, cost, owned: true, bgName: "bench" + benchSlot.Value));
        }

        public override void Dispose()
        {
            Deploy.Changed -= OnDeployChanged;
            base.Dispose();
        }
    }

    /// <summary>DEPLOY CANCEL — clears the current deploy selection.</summary>
    [PluginActionId("com.yourname.tftdeck.deploycancel")]
    public class DeployCancelAction : KeypadBase
    {
        public DeployCancelAction(ISDConnection connection, InitialPayload payload)
            : base(connection, payload)
        {
            _ = Connection.SetImageAsync(KeyImages.HasBg("deploycancel")
                ? KeyImages.BgDataUri("deploycancel")
                : KeyImages.DeployCancelDataUri());
            _ = Connection.SetTitleAsync("");
        }

        public override void KeyPressed(KeyPayload payload) => Deploy.Clear();
        public override void KeyReleased(KeyPayload payload) { }
        public override void OnTick() { }
        public override void ReceivedSettings(ReceivedSettingsPayload payload) { }
        public override void ReceivedGlobalSettings(ReceivedGlobalSettingsPayload payload) { }
        public override void Dispose() { }
    }
}
