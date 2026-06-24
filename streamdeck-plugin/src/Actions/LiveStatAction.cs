using System.Drawing;
using System.Threading.Tasks;
using BarRaider.SdTools;
using Newtonsoft.Json.Linq;
using TftDeck.Bridge;

namespace TftDeck.Actions
{
    /// <summary>
    /// LIVE STAT — renders a single raw value as big text on the key.
    /// The PI picks: gold | stage | level | streak. (No augments, ever.)
    /// Level needs me.xp and streak needs round_outcome; if GEP doesn't emit those,
    /// the key shows "–". Read-only mirror — shows the value, nothing prescriptive.
    /// </summary>
    [PluginActionId("com.yourname.tftdeck.livestat")]
    public class LiveStatAction : LiveActionBase
    {
        private string _stat = "gold"; // gold | stage | level | streak

        public LiveStatAction(ISDConnection connection, InitialPayload payload)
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
            var s = (string)settings?["stat"];
            if (s == "gold" || s == "level" || s == "stage" || s == "streak" || s == "damage") _stat = s;
        }

        private string Caption()
        {
            switch (_stat)
            {
                case "level": return "LEVEL";
                case "stage": return "STAGE";
                case "streak": return "STREAK";
                case "damage": return "DMG";
                default: return "GOLD";
            }
        }

        private string Value()
        {
            switch (_stat)
            {
                case "level": return State.Level?.ToString();
                case "stage": return State.Stage;
                case "streak": return StreakValue();
                case "damage": return State.DamageDealt?.ToString();
                default: return State.Gold?.ToString();
            }
        }

        // "W3" / "L2", or null if no streak yet.
        private string StreakValue()
        {
            if (string.IsNullOrEmpty(State.StreakType) || State.StreakCount <= 0) return null;
            var p = State.StreakType.ToLowerInvariant().StartsWith("w") ? "W" : "L";
            return p + State.StreakCount;
        }

        // Green for a win streak, red for a loss streak; white otherwise.
        private Color? ValueColor()
        {
            if (_stat != "streak" || string.IsNullOrEmpty(State.StreakType)) return null;
            return State.StreakType.ToLowerInvariant().StartsWith("w")
                ? Color.FromArgb(80, 210, 120)
                : Color.FromArgb(230, 90, 90);
        }

        protected override string ComputeToken()
        {
            if (!HasData) return "nodata";
            return _stat + ":" + (Value() ?? "-");
        }

        protected override async Task RenderAsync()
        {
            if (!HasData)
            {
                await Connection.SetImageAsync(KeyImages.NoDataDataUri(Caption()));
                await Connection.SetTitleAsync("");
                return;
            }

            await Connection.SetImageAsync(KeyImages.StatDataUri(Caption(), Value(), ValueColor()));
            await Connection.SetTitleAsync("");
        }
    }
}
