using BarRaider.SdTools;
using TftDeck.Bridge;

namespace TftDeck
{
    public static class Program
    {
        public static void Main(string[] args)
        {
            // Make the process Per-Monitor v2 DPI aware BEFORE anything reads/writes
            // the cursor, so GetCursorPos (calibrate) and SetCursorPos (click) agree.
            Native.TrySetDpiAware();

            // Start the LOCAL bridge: a 127.0.0.1 WebSocket SERVER the Overwolf app
            // pushes live TFT snapshots into. (Overwolf can't host a WS server, so the
            // plugin does.) The live actions read its state; calibrate/click ignore it.
            // Starting it here means the live keys work even before any action loads,
            // and a bridge failure never blocks the manual click/calibrate actions.
            try { BridgeServer.Instance.Start(); }
            catch (System.Exception ex)
            {
                Logger.Instance.LogMessage(TracingLevel.ERROR, $"[Bridge] start failed: {ex.Message}");
            }

            // Pre-fetch the current set's champion art now, in the background, so the
            // first time a champion shows up live (plugin start, or fresh ones appearing
            // after tabbing back into the game) there's no per-champion network stall
            // before its key can render/glow.
            _ = ChampionArt.WarmupAsync();

            // SDWrapper.Run in v6.3.0 takes (string[] args, IUpdateHandler updateHandler).
            // We have no auto-updater, so pass null. Actions are discovered by reflection
            // via their [PluginActionId(...)] attributes.
            SDWrapper.Run(args, null);
        }
    }
}
