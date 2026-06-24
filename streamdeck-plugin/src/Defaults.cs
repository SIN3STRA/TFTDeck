using System;
using System.IO;
using Newtonsoft.Json.Linq;

namespace TftDeck
{
    /// <summary>
    /// Shipped default calibration, loaded from defaults.json next to the plugin exe.
    /// Lets the plugin work out of the box at common resolutions with no calibration.
    /// The user's own calibration always takes precedence (see GlobalStore.GetCoord);
    /// this is only the fallback.
    ///
    /// defaults.json shape (a map of coordinate set -> slot -> point, stored as a % of
    /// the screen the same way live calibration is -- see GlobalStore.PctToPixels):
    /// {
    ///   "1080p": { "Shop 1": { "xPct": 0.26, "yPct": 0.91 }, ... },
    ///   "1440p": { ... }
    /// }
    /// </summary>
    internal static class Defaults
    {
        private static readonly JObject Root = Load();

        private static JObject Load()
        {
            try
            {
                var path = Path.Combine(AppContext.BaseDirectory, "defaults.json");
                if (File.Exists(path)) return JObject.Parse(File.ReadAllText(path));
            }
            catch { /* malformed/missing -> no defaults, user calibrates */ }
            return new JObject();
        }

        /// <summary>Default point for a set+slot, converted to pixels on THIS screen, or
        /// null if there isn't one.</summary>
        public static (int x, int y)? Get(string set, string slot)
        {
            if (Root == null || string.IsNullOrEmpty(set) || string.IsNullOrEmpty(slot)) return null;
            var o = (Root[set] as JObject)?[slot] as JObject;
            if (o?["xPct"] == null || o["yPct"] == null) return null;
            int w = Native.PrimaryScreenWidth(), h = Native.PrimaryScreenHeight();
            if (w <= 0 || h <= 0) return null;
            try { return ((int)Math.Round((double)o["xPct"] * w), (int)Math.Round((double)o["yPct"] * h)); }
            catch { return null; }
        }
    }
}
