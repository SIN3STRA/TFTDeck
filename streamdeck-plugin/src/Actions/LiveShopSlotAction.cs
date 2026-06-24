using System.Threading.Tasks;
using BarRaider.SdTools;
using Newtonsoft.Json.Linq;
using TftDeck.Bridge;

namespace TftDeck.Actions
{
    /// <summary>
    /// LIVE SHOP SLOT — mirrors one of the 5 shop slots: champion art (rarity-framed),
    /// a board-match badge when that champion is already in your composition, and a
    /// pulsing gold glow when buying it would complete a star upgrade. All three mirror
    /// native game state (board + the deterministic combine the game itself shows).
    ///
    /// The PI sets which slot (1-5). Pressing buys via the calibrated "Shop N" slot.
    /// </summary>
    [PluginActionId("com.yourname.tftdeck.liveshop")]
    public class LiveShopSlotAction : LiveActionBase
    {
        private int _slot = 1; // 1..5

        // Cached so the pulse animation can repaint frames without re-fetching.
        private string _curPath;
        private int? _curCost;
        private int? _curStar;

        public LiveShopSlotAction(ISDConnection connection, InitialPayload payload)
            : base(connection, payload)
        {
            LoadSettings(payload?.Settings);
            Invalidate();
        }

        public override void ReceivedSettings(ReceivedSettingsPayload payload)
        {
            LoadSettings(payload?.Settings);
            Invalidate();
        }

        private void LoadSettings(JObject settings)
        {
            if (settings?["slot"] != null && int.TryParse((string)settings["slot"], out int s) && s >= 1 && s <= 5)
                _slot = s;
            LoadCommonSettings(settings); // buyOnPress / coordSet / clickDelayMs
        }

        // Press = buy this shop slot via the calibrated "Shop N" position (the same
        // calibration the standalone Click action uses). Display is unaffected.
        public override void KeyPressed(KeyPayload payload) => BuyCalibratedSlot("Shop " + _slot);

        // Empty/no-data art: prefer the custom "shopN" background, else the drawn card.
        private string SlotImage(string caption, bool noData)
        {
            var bg = "shop" + _slot;
            return KeyImages.HasBg(bg)
                ? KeyImages.SlotBgDataUri(bg, noData)
                : KeyImages.ChampSlotDataUri(caption, noData, shop: true);
        }

        protected override string ComputeToken()
        {
            if (!HasData) return "nodata";
            if (!State.ShopVisible) return "hidden";
            var name = State.ShopSlot(_slot);
            if (name == null) return "empty";
            // Include owned + tier-up star so the key re-renders when they change.
            return "champ:" + name +
                   "|o" + (State.IsOwned(name) ? 1 : 0) +
                   "|s" + (State.TierUpStar(name) ?? 0);
        }

        protected override async Task RenderAsync()
        {
            string caption = "Shop " + _slot;

            if (!HasData)
            {
                SetAnimating(false);
                await Connection.SetImageAsync(SlotImage(caption, true));
                await Connection.SetTitleAsync("");
                return;
            }

            // When the shop is hidden (carousel / between rounds) all slots blank.
            string name = State.ShopVisible ? State.ShopSlot(_slot) : null;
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
            bool owned = State.IsOwned(name);
            int? star = State.TierUpStar(name);

            // Cache for the animation frames.
            _curPath = path; _curCost = cost; _curStar = star;

            await Connection.SetImageAsync(
                KeyImages.ChampionDataUri(path, cost, owned, star, bgName: "shop" + _slot));
            await Connection.SetTitleAsync("");

            // The glow breathes only while you OWN the champion (shop key highlight).
            SetAnimating(owned);
        }

        protected override Task RenderPulseFrameAsync(double phase)
        {
            if (_curPath == null) return Task.CompletedTask;
            return Connection.SetImageAsync(
                KeyImages.ChampionDataUri(_curPath, _curCost, true, _curStar, phase, bgName: "shop" + _slot));
        }
    }
}
