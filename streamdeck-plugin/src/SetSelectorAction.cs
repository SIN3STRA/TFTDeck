using BarRaider.SdTools;
using Newtonsoft.Json.Linq;

namespace TftDeck
{
    /// <summary>
    /// SET SELECTOR: picks which Coordinate Set is "active". On key press it writes
    /// activeSet into global settings. Any CLICK or CALIBRATE key whose coordSet is
    /// left at "(active)" will then follow this choice; keys pinned to an explicit set
    /// ignore it. The key title shows the set it activates and a "*" if it is current.
    /// </summary>
    [PluginActionId("com.yourname.tftdeck.setselector")]
    public class SetSelectorAction : TftActionBase
    {
        public SetSelectorAction(ISDConnection connection, InitialPayload payload)
            : base(connection, payload)
        {
            RefreshTitle();
        }

        public override void KeyPressed(KeyPayload payload)
        {
            // For the selector, coordSet is the set this key activates.
            string target = (string.IsNullOrEmpty(CoordSet) || CoordSet == "(active)")
                ? "1080p"
                : CoordSet;

            // Apply in-process immediately (see GlobalStore.ApplyLocal) so every key's
            // title updates right away instead of waiting on Stream Deck's round-trip.
            JObject updated = GlobalStore.WithActiveSet(target);
            GlobalStore.ApplyLocal(updated);
            _ = Connection.SetGlobalSettingsAsync(updated, true);
        }

        protected override void RefreshTitle()
        {
            string target = (string.IsNullOrEmpty(CoordSet) || CoordSet == "(active)")
                ? "1080p"
                : CoordSet;
            bool isActive = GlobalStore.ActiveSet == target;
            Connection.SetTitleAsync($"Set\n{target}{(isActive ? " *" : "")}", null);
        }
    }
}
