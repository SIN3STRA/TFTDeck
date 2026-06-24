using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using BarRaider.SdTools;
using Newtonsoft.Json.Linq;

namespace TftDeck.Bridge
{
    /// <summary>
    /// Resolves a GEP champion "name" (e.g. "TFT_Garen", "TFT14_Warwick",
    /// "TFT16_Sion") to a local PNG path, downloading + caching art on first use.
    ///
    /// ART SOURCE — settled on CommunityDragon (documented decision):
    ///   Data Dragon's tft-champion catalog is unreliable/often stale for the
    ///   CURRENT set, and its keys do not match the GEP "apiName" form 1:1 across
    ///   sets. CommunityDragon's TFT catalog is keyed by the SAME apiName GEP emits
    ///   (e.g. "TFT14_Warwick"), so it maps cleanly for every set, including the
    ///   newest. We therefore use CommunityDragon as the primary champion-art
    ///   source. (Data Dragon is still the right source for tactician/trait art in
    ///   the separate reference-art work.)
    ///
    ///   Catalog: https://raw.communitydragon.org/latest/cdragon/tft/en_us.json
    ///   Asset:   https://raw.communitydragon.org/latest/game/{squareIcon-lowercased}
    ///
    /// RESILIENT MATCHER (never throws / never crashes on an unknown name):
    ///   1. direct apiName match (case-insensitive)
    ///   2. normalized match: strip the "TFTxx_" set prefix, compare base names
    ///   3. fall back to a generated "unknown champion" placeholder icon
    /// </summary>
    public static class ChampionArt
    {
        private const string CatalogUrl = "https://raw.communitydragon.org/latest/cdragon/tft/en_us.json";
        private const string AssetBase = "https://raw.communitydragon.org/latest/game/";

        // CommunityDragon serves game textures transcoded to PNG. Asset paths in the
        // catalog often end in .tex/.dds; request them as .png and lowercase the path.
        private static string ToAssetUrl(string assetPath)
        {
            var p = assetPath.ToLowerInvariant();
            if (p.EndsWith(".tex") || p.EndsWith(".dds"))
                p = p.Substring(0, p.LastIndexOf('.')) + ".png";
            return AssetBase + p;
        }

        private static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        private static readonly SemaphoreSlim CatalogGate = new SemaphoreSlim(1, 1);
        private static readonly object MapLock = new object();

        private static readonly string CacheDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "TFTDeck", "champ-cache");

        // apiName(lower) -> squareIcon asset path; and normalizedBaseName -> path.
        private static Dictionary<string, string> _byApiName;
        private static Dictionary<string, string> _byBaseName;
        // Parallel cost (rarity tier 1..5) indexes, keyed the same way.
        private static Dictionary<string, int> _byApiCost;
        private static Dictionary<string, int> _byBaseCost;
        // apiNames belonging to the highest-numbered (current) set only -- used to
        // pre-warm just the champions actually in play, not every set CDragon has ever
        // catalogued.
        private static List<string> _currentSetApiNames;
        private static DateTime _catalogLoadedUtc = DateTime.MinValue;

        static ChampionArt()
        {
            try { Directory.CreateDirectory(CacheDir); } catch { }
        }

        /// <summary>
        /// Returns a local PNG path for the champion, or a placeholder path if the
        /// name can't be resolved. Returns null only if even the placeholder can't
        /// be produced. Safe to call for any string; unknown names degrade to a
        /// readable placeholder.
        /// </summary>
        // One gate per champion name: when a page full of live keys renders at once they
        // can all ask for the SAME not-yet-cached champion simultaneously. Without this
        // they'd race to write the same file -- the losers throw ("being used by another
        // process") and silently fall back to a placeholder even though the art exists a
        // moment later. Different champions still fetch fully in parallel.
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, SemaphoreSlim>
            _fetchGates = new System.Collections.Concurrent.ConcurrentDictionary<string, SemaphoreSlim>();

        public static async Task<string> GetImagePathAsync(string gepName)
        {
            if (string.IsNullOrWhiteSpace(gepName)) return null;

            try
            {
                await EnsureCatalogAsync();
                var assetPath = Resolve(gepName);
                if (assetPath == null)
                {
                    Logger.Instance.LogMessage(TracingLevel.WARN,
                        $"[ChampionArt] no match for '{gepName}' — using placeholder");
                    return PlaceholderPath(gepName);
                }

                var local = Path.Combine(CacheDir, SafeFile(gepName) + ".png");
                if (File.Exists(local)) return local;

                var gate = _fetchGates.GetOrAdd(gepName, _ => new SemaphoreSlim(1, 1));
                await gate.WaitAsync();
                try
                {
                    if (File.Exists(local)) return local; // someone else just finished it

                    var url = ToAssetUrl(assetPath);
                    var bytes = await Http.GetByteArrayAsync(url);
                    await File.WriteAllBytesAsync(local, bytes);
                    return local;
                }
                finally
                {
                    gate.Release();
                }
            }
            catch (Exception ex)
            {
                Logger.Instance.LogMessage(TracingLevel.WARN,
                    $"[ChampionArt] fetch failed for '{gepName}': {ex.Message} — placeholder");
                return PlaceholderPath(gepName);
            }
        }

        // ---- Catalog loading (cached on disk for a day) ----

        private static async Task EnsureCatalogAsync()
        {
            lock (MapLock)
            {
                if (_byApiName != null && (DateTime.UtcNow - _catalogLoadedUtc) < TimeSpan.FromHours(24))
                    return;
            }

            await CatalogGate.WaitAsync();
            try
            {
                lock (MapLock)
                {
                    if (_byApiName != null && (DateTime.UtcNow - _catalogLoadedUtc) < TimeSpan.FromHours(24))
                        return;
                }

                string json = await GetCatalogJsonAsync();
                var (byApi, byBase, byApiCost, byBaseCost, currentSetNames) = ParseCatalog(json);

                lock (MapLock)
                {
                    _byApiName = byApi;
                    _byBaseName = byBase;
                    _byApiCost = byApiCost;
                    _byBaseCost = byBaseCost;
                    _currentSetApiNames = currentSetNames;
                    _catalogLoadedUtc = DateTime.UtcNow;
                }
                Logger.Instance.LogMessage(TracingLevel.INFO,
                    $"[ChampionArt] catalog loaded: {byApi.Count} champions (CommunityDragon)");
            }
            finally
            {
                CatalogGate.Release();
            }
        }

        private static async Task<string> GetCatalogJsonAsync()
        {
            var cacheFile = Path.Combine(CacheDir, "cdragon-tft.json");
            // Use a fresh-enough disk copy to avoid hammering the CDN.
            if (File.Exists(cacheFile) &&
                (DateTime.UtcNow - File.GetLastWriteTimeUtc(cacheFile)) < TimeSpan.FromHours(24))
            {
                return await File.ReadAllTextAsync(cacheFile);
            }

            try
            {
                var json = await Http.GetStringAsync(CatalogUrl);
                await File.WriteAllTextAsync(cacheFile, json);
                return json;
            }
            catch
            {
                // Offline: fall back to whatever stale copy we may have.
                if (File.Exists(cacheFile)) return await File.ReadAllTextAsync(cacheFile);
                throw;
            }
        }

        // The cdragon TFT JSON exposes champions under sets["<n>"].champions[] and/or
        // setData[].champions[]. We index every champion we can find by apiName and
        // by a normalized base name. squareIcon/tileIcon hold the asset path.
        private static (Dictionary<string, string>, Dictionary<string, string>,
                        Dictionary<string, int>, Dictionary<string, int>, List<string>) ParseCatalog(string json)
        {
            var byApi = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var byBase = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var byApiCost = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var byBaseCost = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var currentSetApiNames = new List<string>();

            JObject root;
            try { root = JObject.Parse(json); }
            catch { return (byApi, byBase, byApiCost, byBaseCost, currentSetApiNames); }

            // JSON null comes back as a JValue(Null) whose ToString() is "" — so a plain
            // `?.ToString() ?? fallback` never falls through. This treats null properly,
            // which matters for units that only have a tileIcon (e.g. item anvils).
            string Str(JToken t) => (t == null || t.Type == JTokenType.Null) ? null : t.ToString();

            void IngestChampion(JToken champ, List<string> trackInto)
            {
                var apiName = Str(champ["apiName"]);
                if (string.IsNullOrEmpty(apiName)) return;
                var icon = Str(champ["squareIcon"]) ?? Str(champ["tileIcon"]) ?? Str(champ["icon"]);
                if (string.IsNullOrEmpty(icon)) return;

                // apiName is globally unique; exact matches are always preferred.
                byApi[apiName] = icon;
                trackInto?.Add(apiName);

                // Rarity tier (cost 1..5). Some non-playable units have cost 0/absent.
                int? cost = null;
                if (champ["cost"] != null && int.TryParse(champ["cost"].ToString(), out int c)
                    && c >= 1 && c <= 5)
                {
                    cost = c;
                    byApiCost[apiName] = c;
                }

                // Base-name fallback: LAST writer wins. We ingest sets in ascending
                // order below, so the NEWEST set's art wins for a given base name
                // (e.g. "garen" -> the most recent Garen rather than an old one).
                var baseName = NormalizeBase(apiName);
                if (!string.IsNullOrEmpty(baseName))
                {
                    byBase[baseName] = icon;
                    if (cost.HasValue) byBaseCost[baseName] = cost.Value;
                }
            }

            void IngestChampArray(JToken arr, List<string> trackInto = null)
            {
                if (arr is JArray a)
                    foreach (var c in a) IngestChampion(c, trackInto);
            }

            // setData first (lower priority), then sets in ASCENDING set-number order
            // so the highest (newest) set wins the base-name fallback.
            // setData: [ { number:14, champions:[...] }, ... ]
            if (root["setData"] is JArray setData)
                foreach (var s in setData)
                    IngestChampArray(s?["champions"]);

            // sets: { "14": { champions:[...] }, ... }  (keys are set numbers). The LAST
            // (highest-numbered) one is the current set -- track its champions separately
            // so warmup only pre-fetches what's actually relevant to live play.
            if (root["sets"] is JObject sets)
            {
                var setKeys = new System.Collections.Generic.List<string>();
                foreach (var p in sets.Properties()) setKeys.Add(p.Name);
                setKeys.Sort((a, b) =>
                {
                    int.TryParse(a, out int ia);
                    int.TryParse(b, out int ib);
                    return ia.CompareTo(ib);
                });
                for (int i = 0; i < setKeys.Count; i++)
                {
                    bool isCurrent = i == setKeys.Count - 1;
                    IngestChampArray(sets[setKeys[i]]?["champions"], isCurrent ? currentSetApiNames : null);
                }
            }

            return (byApi, byBase, byApiCost, byBaseCost, currentSetApiNames);
        }

        /// <summary>
        /// Pre-fetch and cache every champion in the CURRENT set so there's no per-
        /// champion network stall the first time it shows up live -- e.g. right after
        /// the plugin starts, or when fresh champions appear after tabbing back into
        /// the game. Best-effort, throttled, and fire-and-forget: never blocks plugin
        /// startup or a key press (those just call GetImagePathAsync directly, which
        /// will hit this same on-disk cache once warmup has filled it).
        /// </summary>
        public static async Task WarmupAsync()
        {
            try
            {
                await EnsureCatalogAsync();
                List<string> names;
                lock (MapLock) { names = _currentSetApiNames != null ? new List<string>(_currentSetApiNames) : null; }
                if (names == null || names.Count == 0) return;

                using var gate = new SemaphoreSlim(6);
                var tasks = new List<Task>();
                foreach (var name in names)
                {
                    await gate.WaitAsync();
                    tasks.Add(GetImagePathAsync(name).ContinueWith(_ => gate.Release()));
                }
                await Task.WhenAll(tasks);
                Logger.Instance.LogMessage(TracingLevel.INFO,
                    $"[ChampionArt] warmup cached {names.Count} current-set champions");
            }
            catch (Exception ex)
            {
                Logger.Instance.LogMessage(TracingLevel.WARN, $"[ChampionArt] warmup failed: {ex.Message}");
            }
        }

        /// <summary>
        /// Returns the champion's cost / rarity tier (1..5), or null if unknown.
        /// Cost is a static property of the champion (pure state, not advice) — used
        /// only to draw a rarity-colored border. Resolves via the same direct-then-
        /// normalized matching as the art.
        /// </summary>
        public static async Task<int?> GetCostAsync(string gepName)
        {
            if (string.IsNullOrWhiteSpace(gepName)) return null;
            try
            {
                await EnsureCatalogAsync();
                lock (MapLock)
                {
                    if (_byApiCost != null && _byApiCost.TryGetValue(gepName, out var c)) return c;
                    var baseName = NormalizeBase(gepName);
                    if (!string.IsNullOrEmpty(baseName) && _byBaseCost != null
                        && _byBaseCost.TryGetValue(baseName, out var cb)) return cb;
                }
            }
            catch { /* fall through */ }
            return null;
        }

        // ---- Resolution ----

        private static string Resolve(string gepName)
        {
            lock (MapLock)
            {
                if (_byApiName == null) return null;

                // 1) direct apiName match
                if (_byApiName.TryGetValue(gepName, out var direct)) return direct;

                // 2) normalized base-name match (handles changed set prefixes)
                var baseName = NormalizeBase(gepName);
                if (!string.IsNullOrEmpty(baseName) && _byBaseName.TryGetValue(baseName, out var byBase))
                    return byBase;

                return null;
            }
        }

        // "TFT14_Warwick" -> "warwick"; "TFT_Garen" -> "garen"; "Garen" -> "garen".
        private static string NormalizeBase(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            var stripped = Regex.Replace(name, @"^TFT\d*_", "", RegexOptions.IgnoreCase);
            return stripped.Trim().ToLowerInvariant();
        }

        // ---- Placeholder for unknown / unresolved champions ----

        private static string PlaceholderPath(string gepName)
        {
            try
            {
                var key = "placeholder_" + SafeFile(NormalizeBase(gepName) ?? "unknown");
                var path = Path.Combine(CacheDir, key + ".png");
                if (File.Exists(path)) return path;

                var label = ShortLabel(gepName);
                KeyImages.SaveLabeledPlaceholder(path, label);
                return path;
            }
            catch
            {
                return null;
            }
        }

        private static string ShortLabel(string gepName)
        {
            var b = NormalizeBase(gepName) ?? gepName ?? "?";
            if (b.Length == 0) return "?";
            return char.ToUpperInvariant(b[0]) + (b.Length > 1 ? b.Substring(1) : "");
        }

        private static string SafeFile(string s)
        {
            if (string.IsNullOrEmpty(s)) return "x";
            foreach (var c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
            return s;
        }
    }
}
