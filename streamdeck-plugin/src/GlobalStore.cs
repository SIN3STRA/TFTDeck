using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using BarRaider.SdTools;
using Newtonsoft.Json.Linq;

namespace TftDeck
{
    /// <summary>
    /// The shared coordinate store. It is a thin wrapper over the plugin's GLOBAL
    /// settings JObject so that CALIBRATE keys (writers) and CLICK keys (readers) on
    /// any key or page see the same data, and so it survives Stream Deck restarts.
    ///
    /// Shape of the global settings JSON. Points are stored as a FRACTION of the
    /// primary screen (0..1), not raw pixels -- see PctToPixels/PixelsToPctJson -- so one
    /// calibration pass works at any resolution sharing the same aspect ratio:
    /// {
    ///   "activeSet": "1440p",
    ///   "sets": {
    ///     "1440p": { "Shop 1": { "xPct": 0.26, "yPct": 0.92 }, "Bench 1": { ... } },
    ///     "1080p": { ... }
    ///   }
    /// }
    ///
    /// Every action calls GetGlobalSettingsAsync() on construction; whenever global
    /// settings arrive (ReceivedGlobalSettings) each action calls Apply(...) here.
    /// Writes go through Connection.SetGlobalSettingsAsync(CloneRaw()-mutated, true)
    /// which echoes back to every action and refreshes their titles.
    /// </summary>
    internal static class GlobalStore
    {
        private static readonly object _lock = new object();

        public static JObject Raw { get; private set; } = NewEmpty();

        /// <summary>Raised after Apply() so each action can refresh its key title.</summary>
        public static event Action Updated;

        // No activeSet here: left absent so ActiveSet auto-detects from the resolution
        // until the user explicitly picks one with the Set Selector.
        private static JObject NewEmpty() => new JObject
        {
            ["sets"] = new JObject()
        };

        // Reinstalling the plugin package deletes and recreates its installed folder, and
        // that's where Stream Deck keeps this plugin's global settings -- so a reinstall
        // can wipe some or all calibrated points (even just the ones you haven't touched
        // since). ExportCalibration() mirrors every change to %APPDATA%\TFTDeck (outside
        // the plugin folder, so it survives reinstalls); here we patch in any set/slot
        // that's missing from what Stream Deck sent us, WITHOUT touching anything that's
        // actually present -- a slot you just (re)calibrated always wins over the backup.
        //
        // Apply() fires for EVERY action instance on EVERY global-settings broadcast --
        // i.e. once per key on the deck, on every single calibration press. The recovery
        // work below (disk read of the backup, merge, one-shot import check, and a
        // possible push-back that triggers ANOTHER broadcast to everyone) is only ever
        // needed ONCE, right after startup -- doing it on every press multiplied disk I/O
        // by the key count and could chain into a multi-round broadcast storm, which is
        // what made calibrating feel like it froze the deck for several seconds. Gated to
        // run exactly once per process; every later call is a cheap in-memory replace.
        private static bool _recoveryDone;

        /// <summary>
        /// Replace the local cache with what Stream Deck just sent us. The first time
        /// this is called (per process), also patches in any set/slot missing from the
        /// on-disk backup. Returns true if anything was patched in -- the caller should
        /// push GlobalStore.CloneRaw() back via Connection.SetGlobalSettingsAsync so the
        /// recovery actually persists.
        /// </summary>
        public static bool Apply(JObject fromStreamDeck)
        {
            var sw = Stopwatch.StartNew();

            bool runRecovery;
            lock (_lock) { runRecovery = !_recoveryDone; _recoveryDone = true; }

            if (!runRecovery)
            {
                // Stream Deck can re-deliver the SAME global settings to every TFTDeck
                // action instance repeatedly -- observed 1000+ redundant deliveries
                // within under a minute, around a page switch. With dozens of keys
                // subscribed to Updated, redrawing every single one of them on every
                // redundant delivery compounds into a real, multi-second freeze even
                // though each individual redraw is fast. If this delivery is exactly
                // what we already have, there's nothing to apply -- skip the
                // reassignment, the disk export, and (most importantly) the
                // redraw-everyone notification entirely.
                bool unchanged;
                lock (_lock)
                {
                    unchanged = JToken.DeepEquals(
                            fromStreamDeck?["sets"] as JObject ?? new JObject(),
                            Raw["sets"] as JObject ?? new JObject())
                        && (string)fromStreamDeck?["activeSet"] == (string)Raw["activeSet"];
                }
                if (unchanged)
                {
                    Logger.Instance.LogMessage(TracingLevel.DEBUG,
                        $"[GlobalStore] Apply() short-circuited (unchanged) in {sw.ElapsedMilliseconds}ms");
                    return false;
                }
            }

            var incomingSets = (JObject)(fromStreamDeck?["sets"] as JObject)?.DeepClone() ?? new JObject();
            string activeSet = (string)fromStreamDeck?["activeSet"];
            bool patched = false;

            if (runRecovery)
            {
                if (TryResetOnce())
                {
                    Logger.Instance.LogMessage(TracingLevel.INFO,
                        "[GlobalStore] reset.flag found -- discarding all calibration, starting fresh");
                    incomingSets = new JObject();
                    patched = true;
                }
                else
                {
                    var (backupSets, backupActiveSet) = TryLoadExportedSets();
                    if (backupSets != null)
                    {
                        foreach (var setProp in backupSets.Properties())
                        {
                            if (!(setProp.Value is JObject backupSlots)) continue;
                            if (!(incomingSets[setProp.Name] is JObject liveSlots))
                            {
                                liveSlots = new JObject();
                                incomingSets[setProp.Name] = liveSlots;
                            }
                            foreach (var slotProp in backupSlots.Properties())
                            {
                                if (liveSlots[slotProp.Name] != null) continue; // live data wins
                                liveSlots[slotProp.Name] = slotProp.Value.DeepClone();
                                patched = true;
                            }
                        }
                    }
                    // Don't force activeSet — absent means "auto-detect by resolution" --
                    // UNLESS Stream Deck sent us nothing for it AND the backup remembers one
                    // (it survives reinstalls; auto-detect doesn't on multi-monitor setups).
                    if (activeSet == null && backupActiveSet != null) { activeSet = backupActiveSet; patched = true; }

                    if (TryImportOnce(incomingSets, ref activeSet)) patched = true;
                }
            }

            lock (_lock)
            {
                Raw = new JObject { ["sets"] = incomingSets };
                if (activeSet != null) Raw["activeSet"] = activeSet;
            }

            ExportCalibration(); // mirror to a readable file so it can be shared as defaults
            Updated?.Invoke();
            Logger.Instance.LogMessage(TracingLevel.DEBUG,
                $"[GlobalStore] Apply() done in {sw.ElapsedMilliseconds}ms (recovery={runRecovery}, patched={patched})");
            return patched;
        }

        /// <summary>One-shot reset: if %APPDATA%\TFTDeck\reset.flag exists, delete it and
        /// signal the caller to wipe all calibration (activeSet is left untouched -- only
        /// the recorded x,y points are discarded). Create the file yourself (any content,
        /// even empty) to trigger a clean-slate recalibration on next launch.</summary>
        private static bool TryResetOnce()
        {
            string path = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "TFTDeck", "reset.flag");
            if (!File.Exists(path)) return false;
            try { File.Delete(path); } catch { /* best-effort */ }
            try { File.Delete(Path.Combine(Path.GetDirectoryName(path), "calibration-export.json")); } catch { }
            return true;
        }

        /// <summary>
        /// One-shot calibration import: if %APPDATA%\TFTDeck\import.json exists (you drop
        /// a corrected/consolidated calibration file there), treat it as AUTHORITATIVE --
        /// for every set/slot it defines, overwrite the live value (unlike the gap-filling
        /// backup recovery above) and scrub that same slot name out of every OTHER set so
        /// it can't be found in the wrong resolution bucket. Pins activeSet to the
        /// imported set so auto-detection can't split future writes across buckets again.
        /// Deletes the file on success so it only runs once.
        /// </summary>
        private static bool TryImportOnce(JObject incomingSets, ref string activeSet)
        {
            string path = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "TFTDeck", "import.json");
            JObject import;
            try
            {
                if (!File.Exists(path)) return false;
                import = JObject.Parse(File.ReadAllText(path));
            }
            catch { return false; }

            var sets = incomingSets;
            string lastSetName = null;
            foreach (var setProp in import.Properties())
            {
                if (!(setProp.Value is JObject importSlots)) continue;
                lastSetName = setProp.Name;
                if (!(sets[setProp.Name] is JObject liveSlots))
                {
                    liveSlots = new JObject();
                    sets[setProp.Name] = liveSlots;
                }
                foreach (var slotProp in importSlots.Properties())
                {
                    liveSlots[slotProp.Name] = slotProp.Value.DeepClone();
                    foreach (var otherSet in sets.Properties().ToList())
                    {
                        if (otherSet.Name == setProp.Name) continue;
                        (otherSet.Value as JObject)?.Remove(slotProp.Name);
                    }
                }
            }
            if (lastSetName != null) activeSet = lastSetName;

            try { File.Delete(path); } catch { /* best-effort */ }
            return true;
        }

        /// <summary>Read back the last-exported calibration (sets + active set), if any.
        /// Tolerates both the current {activeSet, sets} shape and the older bare
        /// {"&lt;setname&gt;": {...}} shape. Null sets if missing/junk.</summary>
        private static (JObject sets, string activeSet) TryLoadExportedSets()
        {
            try
            {
                var path = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "TFTDeck", "calibration-export.json");
                if (!File.Exists(path)) return (null, null);
                var obj = JObject.Parse(File.ReadAllText(path));
                if (obj["sets"] is JObject wrapped)
                    return (wrapped.Count > 0 ? wrapped : null, (string)obj["activeSet"]);
                return (obj.Count > 0 ? obj : null, null); // older bare-format backup
            }
            catch { return (null, null); }
        }

        // Mirror the current calibration to %APPDATA%\TFTDeck\calibration-export.json
        // whenever it changes. This is how a tester/user hands their 1080p/1440p maps
        // back to be baked into the shipped defaults.json — open the file and send it.
        // Includes activeSet so a reinstall can restore the EXPLICIT choice too, instead
        // of falling back to resolution auto-detection (unreliable on multi-monitor rigs).
        private static string _lastExport;
        private static void ExportCalibration()
        {
            try
            {
                string json;
                lock (_lock)
                {
                    var snapshot = new JObject { ["sets"] = Raw["sets"] as JObject ?? new JObject() };
                    if (Raw["activeSet"] != null) snapshot["activeSet"] = Raw["activeSet"];
                    json = snapshot.ToString();
                }
                if (json == _lastExport) return;
                _lastExport = json;
                var dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TFTDeck");
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, "calibration-export.json"), json);
            }
            catch { /* export is best-effort */ }
        }

        /// <summary>Path the export file is written to. Exposed so an "Export Calibration"
        /// key can reveal it (e.g. open it in Explorer) after forcing a fresh write.</summary>
        public static string ExportFilePath() => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "TFTDeck", "calibration-export.json");

        /// <summary>Force a write even if nothing changed since the last export (the normal
        /// path skips writing when the content is identical). Used by the manual "Export
        /// Calibration" button so pressing it always produces a fresh, current file.</summary>
        public static void ForceExport()
        {
            _lastExport = null;
            ExportCalibration();
        }

        /// <summary>
        /// The active coordinate set. If the user picked one (via Set Selector) we use
        /// that; otherwise we auto-detect it from the primary screen resolution so the
        /// shipped 1080p/1440p defaults "just work" without a manual Set Selector press.
        /// </summary>
        public static string ActiveSet
        {
            get { lock (_lock) { return (string)Raw["activeSet"] ?? ResolutionSet(); } }
        }

        /// <summary>Map the primary screen width to a default set name.</summary>
        public static string ResolutionSet()
        {
            int w = Native.PrimaryScreenWidth();
            if (w >= 3840) return "4K";
            if (w >= 2560) return "1440p";
            return "1080p"; // also the fallback if detection fails (w == 0)
        }

        /// <summary>Deep clone for mutation before pushing back to Stream Deck.</summary>
        public static JObject CloneRaw()
        {
            lock (_lock) { return (JObject)Raw.DeepClone(); }
        }

        /// <summary>
        /// Apply a change that originated locally (a Calibrate or Set Selector press) —
        /// updates Raw and fires Updated synchronously, in-process, so every action's
        /// display refreshes immediately. Calibrate/Selector used to depend on Stream
        /// Deck's own broadcast round-trip (await SetGlobalSettingsAsync, wait for the
        /// echo) for this, which meant a slow IPC round-trip stalled the key's own visual
        /// feedback AND every other key for as long as it took. GlobalStore is a single
        /// static shared by every action in this process, so none of that round-trip was
        /// actually needed for in-process sync — only for persistence, which the caller
        /// should still do, but as a fire-and-forget that nothing waits on.
        /// </summary>
        public static void ApplyLocal(JObject updated)
        {
            SetRawLocal(updated);
            NotifyOthers();
        }

        /// <summary>
        /// Update Raw immediately but DON'T notify other actions or export yet. Pair with
        /// NotifyOthers() right after refreshing the calling key's OWN display. Stream
        /// Deck's hardware paints image updates roughly in the order we send them, and
        /// Updated's subscriber loop can have 20-40+ keys on a busy page -- if the key you
        /// just physically pressed is, say, #15 in that loop, its own visual update sits
        /// behind 14 others that the user wasn't even looking at. Refreshing the pressed
        /// key FIRST (using the now-current data) means its feedback is never queued
        /// behind keys nobody is watching.
        /// </summary>
        public static void SetRawLocal(JObject updated)
        {
            lock (_lock) { Raw = (JObject)updated.DeepClone(); }
        }

        /// <summary>Export to disk and notify every OTHER subscribed action so their
        /// display catches up. Call after the pressed key has already refreshed itself.</summary>
        public static void NotifyOthers()
        {
            var sw = Stopwatch.StartNew();
            ExportCalibration();
            var afterExport = sw.ElapsedMilliseconds;
            Updated?.Invoke(); // synchronously calls every OTHER action's RefreshTitle()
            Logger.Instance.LogMessage(TracingLevel.DEBUG,
                $"[GlobalStore] NotifyOthers: export={afterExport}ms refreshAll={sw.ElapsedMilliseconds - afterExport}ms " +
                $"total={sw.ElapsedMilliseconds}ms");
        }

        public static string[] SetNames()
        {
            lock (_lock)
            {
                var sets = Raw["sets"] as JObject;
                return sets == null ? Array.Empty<string>() : sets.Properties().Select(p => p.Name).ToArray();
            }
        }

        // The PI's "Coordinate Set" field is free text (so any custom name works), which
        // means a stray leading/trailing space typed or pasted into ONE key's field is
        // invisible in the input box but creates a SEPARATE, silently-orphaned bucket
        // ("1440p " != "1440p") that this one key alone reads/writes from then on. Trim
        // at every entry point so that class of bug can't happen.
        private static string Norm(string s) => string.IsNullOrEmpty(s) ? s : s.Trim();

        // Coordinates are stored as a FRACTION of the primary screen (xPct/yPct, 0..1),
        // not raw pixels. Converting at read/write time instead of storing absolute
        // pixels means one calibration pass works on any resolution of the same aspect
        // ratio -- no more "which bucket" auto-detect guessing, and a borderless lower
        // internal render resolution on a bigger physical panel still calibrates
        // correctly for someone with a real monitor at that resolution, since both
        // express the same on-screen position as the same fraction of a 16:9 frame.
        private static (int x, int y)? PctToPixels(JObject slotObj)
        {
            if (slotObj?["xPct"] == null || slotObj["yPct"] == null) return null;
            int w = Native.PrimaryScreenWidth(), h = Native.PrimaryScreenHeight();
            if (w <= 0 || h <= 0) return null;
            try
            {
                double xp = (double)slotObj["xPct"], yp = (double)slotObj["yPct"];
                return ((int)Math.Round(xp * w), (int)Math.Round(yp * h));
            }
            catch { return null; }
        }

        private static JObject PixelsToPctJson(int x, int y)
        {
            int w = Native.PrimaryScreenWidth(), h = Native.PrimaryScreenHeight();
            double xp = w > 0 ? (double)x / w : 0;
            double yp = h > 0 ? (double)y / h : 0;
            return new JObject { ["xPct"] = Math.Round(xp, 6), ["yPct"] = Math.Round(yp, 6) };
        }

        /// <summary>TFT's board is 4 rows x 7 columns of hexes per side (since Set 2) --
        /// stable, real game geometry, not something we need to calibrate per-user.</summary>
        public const int RowColumns = 7;

        private static readonly System.Text.RegularExpressions.Regex RowColRegex =
            new System.Text.RegularExpressions.Regex(@"^Row (\d+) Col (\d+)$",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        /// <summary>
        /// Look up a calibrated point, converted to pixels on THIS screen. The user's own
        /// calibration wins; if they haven't calibrated this slot for this set, fall back
        /// to the SHIPPED defaults so the plugin is usable out of the box. Null if neither
        /// has it. Also understands the synthetic "Row N Col C" address a row dial uses
        /// (see GetRowColumnCoord) so it can be passed around as an ordinary slot name
        /// everywhere a calibrated slot already is (Deploy.SelectedSlotName, PlaceAsync,
        /// the bench/hex actions) without those callers needing to know it's interpolated.
        /// </summary>
        public static (int x, int y)? GetCoord(string set, string slot)
        {
            set = Norm(set); slot = Norm(slot);
            if (!string.IsNullOrEmpty(slot))
            {
                var m = RowColRegex.Match(slot);
                if (m.Success)
                    return GetRowColumnCoord(set, int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), RowColumns);
            }
            lock (_lock)
            {
                if (string.IsNullOrEmpty(set) || string.IsNullOrEmpty(slot)) return null;
                var px = PctToPixels((Raw["sets"]?[set] as JObject)?[slot] as JObject);
                if (px.HasValue) return px;
            }
            // Fall back to the bundled defaults for this resolution.
            return Defaults.Get(set, slot);
        }

        /// <summary>
        /// A board hex addressed by row (1..4, calibrated as "Row N Left" / "Row N Right")
        /// and column (1..totalColumns), interpolated evenly between those two endpoints --
        /// TFT's hex spacing within a row is uniform, so two calibrated points are enough
        /// to derive the other 5. Column 1 = the Left point, totalColumns = the Right point.
        /// </summary>
        public static (int x, int y)? GetRowColumnCoord(string set, int row, int column, int totalColumns)
        {
            var left = GetCoord(set, $"Row {row} Left");
            var right = GetCoord(set, $"Row {row} Right");
            if (!left.HasValue || !right.HasValue) return null;
            if (totalColumns <= 1) return left;
            double t = (double)(System.Math.Clamp(column, 1, totalColumns) - 1) / (totalColumns - 1);
            int x = (int)System.Math.Round(left.Value.x + (right.Value.x - left.Value.x) * t);
            int y = (int)System.Math.Round(left.Value.y + (right.Value.y - left.Value.y) * t);
            return (x, y);
        }

        /// <summary>The user's OWN calibrated point (no defaults fallback), converted to
        /// pixels on THIS screen. Used by the Calibrate key so it reflects what the user
        /// actually recorded.</summary>
        public static (int x, int y)? GetUserCoord(string set, string slot)
        {
            set = Norm(set); slot = Norm(slot);
            lock (_lock)
            {
                if (string.IsNullOrEmpty(set) || string.IsNullOrEmpty(slot)) return null;
                return PctToPixels((Raw["sets"]?[set] as JObject)?[slot] as JObject);
            }
        }

        // ---- Mutators: build a clone, change it, caller pushes it to Stream Deck ----

        /// <summary>Record a calibrated point as a % of THIS screen (see PixelsToPctJson).
        /// x,y are the raw pixels GetCursorPos just read.</summary>
        public static JObject WithCoord(string set, string slot, int x, int y)
        {
            set = Norm(set); slot = Norm(slot);
            var raw = CloneRaw();
            var sets = (JObject)raw["sets"];
            if (sets[set] == null) sets[set] = new JObject();
            ((JObject)sets[set])[slot] = PixelsToPctJson(x, y);
            return raw;
        }

        public static JObject WithActiveSet(string set)
        {
            set = Norm(set);
            var raw = CloneRaw();
            raw["activeSet"] = set;
            // Make sure the set exists as a (possibly empty) bucket so it shows up in lists.
            var sets = (JObject)raw["sets"];
            if (sets[set] == null) sets[set] = new JObject();
            return raw;
        }
    }
}
