using System;
using BarRaider.SdTools;
using BarRaider.SdTools.Events;          // SendToPlugin
using BarRaider.SdTools.Wrappers;        // SDEventReceivedEventArgs<T>
using Newtonsoft.Json.Linq;

namespace TftDeck
{
    /// <summary>
    /// Common plumbing for all three actions: it loads the shared global store,
    /// keeps the key title in sync, and wires up the property-inspector message hook.
    /// </summary>
    public abstract class TftActionBase : KeypadBase
    {
        protected string CoordSet = "(active)"; // "(active)" => follow the Set Selector
        protected string SlotName = "";

        protected TftActionBase(ISDConnection connection, InitialPayload payload)
            : base(connection, payload)
        {
            LoadSettings(payload?.Settings);

            // ---------------------------------------------------------------
            // PI -> PLUGIN MESSAGE HOOK (version-specific!)
            // In StreamDeck-Tools v6.3.0 the property inspector's `sendToPlugin`
            // messages arrive via the SDConnection.OnSendToPlugin EVENT, with args
            // of type SDEventReceivedEventArgs<SendToPlugin>. (Older docs reference a
            // `SendToPlugin(JObject)` override or a `ReceivedSendToPlugin` method --
            // those do NOT exist here. Verified by reflecting the restored package.)
            // ---------------------------------------------------------------
            Connection.OnSendToPlugin += Connection_OnSendToPlugin;

            GlobalStore.Updated += OnGlobalStoreUpdated;

            // Pull the current global settings; the echo arrives at ReceivedGlobalSettings.
            Connection.GetGlobalSettingsAsync();
        }

        /// <summary>The coordinate set this action effectively uses right now.</summary>
        protected string EffectiveSet()
        {
            // Trimmed so a stray space typed/pasted into the free-text PI field can't
            // make this look like an explicit set name instead of the "(active)" sentinel
            // (GlobalStore itself also trims set names on every read/write).
            var c = CoordSet?.Trim();
            return (string.IsNullOrEmpty(c) || c == "(active)")
                ? GlobalStore.ActiveSet
                : c;
        }

        private void LoadSettings(JObject settings)
        {
            if (settings == null) return;
            if (settings["coordSet"] != null) CoordSet = (string)settings["coordSet"];
            if (settings["slotName"] != null) SlotName = (string)settings["slotName"];
            OnSettingsLoaded(settings);
        }

        /// <summary>Override to read action-specific settings (e.g. click delay).</summary>
        protected virtual void OnSettingsLoaded(JObject settings) { }

        /// <summary>Override to set the key title from current settings + store state.</summary>
        protected abstract void RefreshTitle();

        private void OnGlobalStoreUpdated() => RefreshTitle();

        // ---- StreamDeck-Tools overrides (signatures verified against v6.3.0) ----

        public override void ReceivedSettings(ReceivedSettingsPayload payload)
        {
            LoadSettings(payload?.Settings);
            RefreshTitle();
        }

        public override void ReceivedGlobalSettings(ReceivedGlobalSettingsPayload payload)
        {
            // Apply() raises Updated -> RefreshTitle on all actions. If it just recovered
            // calibration from the on-disk backup (Stream Deck's own copy got wiped by a
            // plugin reinstall), push the restored data back so it actually persists.
            if (GlobalStore.Apply(payload?.Settings))
                _ = Connection.SetGlobalSettingsAsync(GlobalStore.CloneRaw(), true);
        }

        public override void KeyReleased(KeyPayload payload) { }

        public override void OnTick() { }

        public override void Dispose()
        {
            Connection.OnSendToPlugin -= Connection_OnSendToPlugin;
            GlobalStore.Updated -= OnGlobalStoreUpdated;
        }

        // ---- PI message handling ----

        private async void Connection_OnSendToPlugin(object sender, SDEventReceivedEventArgs<SendToPlugin> e)
        {
            JObject payload = e?.Event?.Payload;
            if (payload == null) return;

            // The PIs ask for the list of known coordinate sets to populate their dropdowns.
            if ((string)payload["command"] == "getSets")
            {
                var resp = new JObject
                {
                    ["event"] = "setsList",
                    ["activeSet"] = GlobalStore.ActiveSet,
                    ["sets"] = new JArray(GlobalStore.SetNames())
                };
                await Connection.SendToPropertyInspectorAsync(resp);
            }
        }
    }
}
