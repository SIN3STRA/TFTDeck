using System.Threading.Tasks;
using BarRaider.SdTools;
using Newtonsoft.Json.Linq;
using TftDeck;            // Deploy
using TftDeck.Bridge;

namespace TftDeck.Actions
{
    /// <summary>
    /// LIVE BENCH SLOT — shows one of the 9 bench champions AND is the interaction key
    /// for moving units. One row of these does it all:
    ///   - tap a unit            -> pick it up (the key glows);
    ///   - tap another bench slot -> move the held unit there (reorganize the bench);
    ///   - tap a Deploy Hex       -> deploy the held unit to the board;
    ///   - tap the held unit again -> put it down.
    /// Selection is shared via Deploy.SelectedSlotName, so the same pick-up works for
    /// bench moves AND board deploys (and a held board unit can be dropped back here
    /// too). Pure calibrated input (needs "Bench N" calibrated); drag-only — TFT's
    /// bench/board UI only responds to an actual held drag, not two separate clicks.
    /// </summary>
    [PluginActionId("com.yourname.tftdeck.livebench")]
    public class LiveBenchSlotAction : LiveActionBase
    {
        private int _slot = 1; // 1..9

        // Cached so the glow animation can repaint frames without re-fetching.
        private string _curPath;
        private int? _curCost;
        private int _curUnitStar = 1;

        public LiveBenchSlotAction(ISDConnection connection, InitialPayload payload)
            : base(connection, payload)
        {
            LoadSettings(payload?.Settings);
            Deploy.Changed += OnDeployChanged;
            Invalidate();
        }

        public override void ReceivedSettings(ReceivedSettingsPayload payload)
        {
            LoadSettings(payload?.Settings);
            Invalidate();
        }

        private string SlotName => "Bench " + _slot;

        private void LoadSettings(JObject settings)
        {
            if (settings?["slot"] != null && int.TryParse((string)settings["slot"], out int s) && s >= 1 && s <= 9)
                _slot = s;
            LoadCommonSettings(settings); // coordSet / clickDelayMs
        }

        private void OnDeployChanged() => RequestRender();
        private bool Selected => Deploy.SelectedSlotName == SlotName;

        // The unified pick-up / move / put-down press.
        public override async void KeyPressed(KeyPayload payload)
        {
            Logger.Instance.LogMessage(TracingLevel.INFO, $"[LiveBench] KeyPressed received, slot={SlotName}");
            var sel = Deploy.SelectedSlotName;

            if (sel == SlotName) { Deploy.Clear(); return; }    // tap the held unit -> put down

            if (sel != null)                                     // holding another slot -> move it here
            {
                bool ok = await Deploy.PlaceAsync(EffectiveSet(), SlotName);
                if (!ok) await Connection.ShowAlert();
                return;
            }

            // Nothing held -> pick this unit up. Only blocked if we KNOW the slot is empty.
            if (HasData && State.BenchSlot(_slot) == null) { await Connection.ShowAlert(); return; }
            Deploy.Select(SlotName);
        }

        // Empty/no-data art: prefer the custom "benchN" background, else the drawn card.
        private string SlotImage(string caption, bool noData)
        {
            var bg = "bench" + _slot;
            return KeyImages.HasBg(bg)
                ? KeyImages.SlotBgDataUri(bg, noData)
                : KeyImages.ChampSlotDataUri(caption, noData, shop: false);
        }

        protected override string ComputeToken()
        {
            if (!HasData) return "nodata";
            var name = State.BenchSlot(_slot);
            if (name == null) return "empty";
            // Glow when selected (picked up) or when the same champ is in the shop.
            return "champ:" + name + "|u" + (State.BenchStar(_slot) ?? 1) +
                   "|g" + (State.IsInShop(name) ? 1 : 0) + "|sel" + (Selected ? 1 : 0);
        }

        protected override async Task RenderAsync()
        {
            string caption = "Bench " + _slot;

            if (!HasData)
            {
                SetAnimating(false);
                await Connection.SetImageAsync(SlotImage(caption, true));
                await Connection.SetTitleAsync("");
                return;
            }

            var name = State.BenchSlot(_slot);
            if (name == null)
            {
                SetAnimating(false);
                await Connection.SetImageAsync(SlotImage(caption, false));
                await Connection.SetTitleAsync("");
                return;
            }

            var path = await ChampionArt.GetImagePathAsync(name);
            if (path == null)
            {
                SetAnimating(false);
                await Connection.SetImageAsync(SlotImage(caption, false));
                return;
            }

            var cost = await ChampionArt.GetCostAsync(name);
            int unitStar = State.BenchStar(_slot) ?? 1;
            // Glow if picked up (selected) OR the same champ is currently in the shop.
            bool glow = Selected || State.IsInShop(name);

            _curPath = path; _curCost = cost; _curUnitStar = unitStar;

            await Connection.SetImageAsync(
                KeyImages.ChampionDataUri(path, cost, owned: glow, unitStar: unitStar, bgName: "bench" + _slot));
            await Connection.SetTitleAsync("");
            SetAnimating(glow);
        }

        protected override Task RenderPulseFrameAsync(double phase)
        {
            if (_curPath == null) return Task.CompletedTask;
            return Connection.SetImageAsync(
                KeyImages.ChampionDataUri(_curPath, _curCost, owned: true, pulse: phase,
                    unitStar: _curUnitStar, bgName: "bench" + _slot));
        }

        public override void Dispose()
        {
            Deploy.Changed -= OnDeployChanged;
            base.Dispose();
        }
    }
}
