using System;
using System.Diagnostics;
using BarRaider.SdTools;

namespace TftDeck.Actions
{
    /// <summary>
    /// TEMPORARY / debug action: forces a fresh write of the calibration backup file
    /// and opens its containing folder in Explorer so you can grab it and hand it over
    /// (e.g. to fold a clean resolution map into the shipped defaults.json). Press once
    /// after finishing a full recalibration pass. Safe to delete this action + its
    /// manifest entry once you no longer need to export a calibration set.
    /// </summary>
    [PluginActionId("com.yourname.tftdeck.exportcal")]
    public class ExportCalibrationAction : KeypadBase
    {
        public ExportCalibrationAction(ISDConnection connection, InitialPayload payload)
            : base(connection, payload)
        {
            _ = Connection.SetTitleAsync("Export\nCalibration");
        }

        public override void KeyPressed(KeyPayload payload)
        {
            GlobalStore.ForceExport();
            var path = GlobalStore.ExportFilePath();
            Logger.Instance.LogMessage(TracingLevel.INFO, $"[ExportCal] wrote {path}");
            try
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                Logger.Instance.LogMessage(TracingLevel.WARN, $"[ExportCal] couldn't open Explorer: {ex.Message}");
            }
            _ = Connection.ShowOk();
        }

        public override void KeyReleased(KeyPayload payload) { }
        public override void OnTick() { }
        public override void ReceivedSettings(ReceivedSettingsPayload payload) { }
        public override void ReceivedGlobalSettings(ReceivedGlobalSettingsPayload payload) { }
        public override void Dispose() { }
    }
}
