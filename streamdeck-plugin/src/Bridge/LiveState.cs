using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace TftDeck.Bridge
{
    /// <summary>
    /// An immutable snapshot of the live TFT state received from the bridge.
    /// This mirrors the normalized wire contract the Overwolf app pushes:
    ///
    ///   { shop:[name|null x5], bench:{slot:name,...}, gold:int, level:int,
    ///     stage:"3-3", shopVisible:bool, isTft:bool }
    ///
    /// COMPLIANCE: this carries ONLY shop/bench champions and gold/level/stage.
    /// There is deliberately no augments field anywhere in this type.
    ///
    /// Parsing is defensive: any field may be missing, null, or the wrong type.
    /// Champion names are passed through verbatim (e.g. "TFT_Garen",
    /// "TFT14_Warwick"); name->art mapping happens later in ChampionArt.
    /// </summary>
    public sealed class LiveState
    {
        /// <summary>Always length 5. A null entry = empty / sold / shop hidden.</summary>
        public string[] Shop { get; }

        /// <summary>Sparse: only slots (1..9) that actually hold a champion.</summary>
        public IReadOnlyDictionary<string, string> Bench { get; }

        public int? Gold { get; }
        public int? Level { get; }
        public string Stage { get; }
        public int? DamageDealt { get; }
        public bool ShopVisible { get; }
        public bool IsTft { get; }

        private readonly HashSet<string> _owned;
        private readonly Dictionary<string, int> _tierUp;
        private readonly Dictionary<string, int> _benchStars;

        /// <summary>Current streak: "win" / "loss" / null, and its length.</summary>
        public string StreakType { get; }
        public int StreakCount { get; }

        /// <summary>When this snapshot arrived (UTC). Used for the "no data" state.</summary>
        public DateTime ReceivedUtc { get; }

        public static readonly LiveState Empty = new LiveState(
            new string[5], new Dictionary<string, string>(), null, null, null, null, true, false,
            new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase),
            new Dictionary<string, int>(), null, 0, DateTime.MinValue);

        private LiveState(string[] shop, IReadOnlyDictionary<string, string> bench,
            int? gold, int? level, string stage, int? damageDealt, bool shopVisible, bool isTft,
            HashSet<string> owned, Dictionary<string, int> tierUp,
            Dictionary<string, int> benchStars, string streakType, int streakCount,
            DateTime receivedUtc)
        {
            Shop = shop;
            Bench = bench;
            Gold = gold;
            Level = level;
            Stage = stage;
            DamageDealt = damageDealt;
            ShopVisible = shopVisible;
            IsTft = isTft;
            _owned = owned;
            _tierUp = tierUp;
            _benchStars = benchStars;
            StreakType = streakType;
            StreakCount = streakCount;
            ReceivedUtc = receivedUtc;
        }

        /// <summary>Star level (1/2/3) of the champion on bench slot 1..9, or null.</summary>
        public int? BenchStar(int slot1to9)
        {
            if (_benchStars != null && _benchStars.TryGetValue(slot1to9.ToString(), out var s)) return s;
            return null;
        }

        /// <summary>Do you already own this champion anywhere (board or bench)?</summary>
        public bool IsOwned(string name) =>
            !string.IsNullOrEmpty(name) && _owned != null && _owned.Contains(name);

        /// <summary>Is this champion currently available in the shop? (used to glow
        /// matching bench copies in sync with the shop key).</summary>
        public bool IsInShop(string name)
        {
            if (string.IsNullOrEmpty(name) || !ShopVisible) return false;
            foreach (var s in Shop)
                if (string.Equals(s, name, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        /// <summary>
        /// If buying this champion now completes an upgrade, the RESULTING star level
        /// (2 = silver, 3 = gold); otherwise null.
        /// </summary>
        public int? TierUpStar(string name)
        {
            if (!string.IsNullOrEmpty(name) && _tierUp != null && _tierUp.TryGetValue(name, out var s))
                return s;
            return null;
        }

        /// <summary>Champion name in shop slot 1..5, or null. Out-of-range returns null.</summary>
        public string ShopSlot(int slot1to5)
        {
            if (slot1to5 < 1 || slot1to5 > 5) return null;
            return Shop[slot1to5 - 1];
        }

        /// <summary>Champion name on bench slot 1..9, or null if that slot is empty/absent.</summary>
        public string BenchSlot(int slot1to9)
        {
            if (Bench != null && Bench.TryGetValue(slot1to9.ToString(), out var name)) return name;
            return null;
        }

        /// <summary>
        /// Parse a normalized snapshot JObject into a LiveState. Tolerates missing
        /// fields and wrong types — never throws on malformed input.
        /// </summary>
        public static LiveState FromJson(JObject o)
        {
            if (o == null) return Empty;

            // shop -> exactly 5 entries, nulls preserved.
            var shop = new string[5];
            if (o["shop"] is JArray arr)
            {
                for (int i = 0; i < 5 && i < arr.Count; i++)
                {
                    shop[i] = AsName(arr[i]);
                }
            }

            // bench -> sparse dictionary { "1": name, ... } keeping only real champs.
            var bench = new Dictionary<string, string>();
            if (o["bench"] is JObject benchObj)
            {
                foreach (var prop in benchObj.Properties())
                {
                    var name = AsName(prop.Value);
                    if (!string.IsNullOrEmpty(name)) bench[prop.Name] = name;
                }
            }

            int? gold = AsInt(o["gold"]);
            int? level = AsInt(o["level"]);
            int? damageDealt = AsInt(o["damageDealt"]);
            string stage = o["stage"] != null && o["stage"].Type != JTokenType.Null
                ? o["stage"].ToString() : null;

            bool shopVisible = o["shopVisible"] == null || o["shopVisible"].Type == JTokenType.Null
                ? true
                : (bool?)SafeBool(o["shopVisible"]) ?? true;
            bool isTft = (bool?)SafeBool(o["isTft"]) ?? false;

            var owned = NameSet(o["owned"]);
            var tierUp = TierUpMap(o["tierUp"]);
            var benchStars = IntMap(o["benchStars"]);

            string streakType = null;
            int streakCount = 0;
            if (o["streak"] is JObject st)
            {
                streakType = st["type"]?.ToString();
                streakCount = AsInt(st["count"]) ?? 0;
            }

            return new LiveState(shop, bench, gold, level, stage, damageDealt, shopVisible, isTft,
                owned, tierUp, benchStars, streakType, streakCount, DateTime.UtcNow);
        }

        // Parse { "1": 2, "9": 1, ... } into a slot->int map.
        private static Dictionary<string, int> IntMap(JToken t)
        {
            var map = new Dictionary<string, int>();
            if (t is JObject obj)
                foreach (var prop in obj.Properties())
                {
                    var v = AsInt(prop.Value);
                    if (v.HasValue) map[prop.Name] = v.Value;
                }
            return map;
        }

        // Parse a JSON array of champion names into a case-insensitive set.
        private static HashSet<string> NameSet(JToken t)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (t is JArray arr)
            {
                foreach (var item in arr)
                {
                    var s = AsName(item);
                    if (!string.IsNullOrEmpty(s)) set.Add(s);
                }
            }
            return set;
        }

        // Parse { "name": 2|3, ... } into a case-insensitive name->star map.
        private static Dictionary<string, int> TierUpMap(JToken t)
        {
            var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (t is JObject obj)
            {
                foreach (var prop in obj.Properties())
                {
                    var star = AsInt(prop.Value) ?? 2;
                    if (star < 2) star = 2;
                    if (star > 3) star = 3;
                    map[prop.Name] = star;
                }
            }
            return map;
        }

        // Treat "", "Sold", "EMPTY", "none" (any case) and null as "no champion".
        private static string AsName(JToken t)
        {
            if (t == null || t.Type == JTokenType.Null) return null;
            var s = t.Type == JTokenType.Object ? t["name"]?.ToString() : t.ToString();
            if (string.IsNullOrWhiteSpace(s)) return null;
            var low = s.Trim().ToLowerInvariant();
            if (low == "sold" || low == "empty" || low == "none") return null;
            return s.Trim();
        }

        private static int? AsInt(JToken t)
        {
            if (t == null || t.Type == JTokenType.Null) return null;
            if (t.Type == JTokenType.Integer) return (int)t;
            if (int.TryParse(new string(System.Linq.Enumerable.ToArray(
                System.Linq.Enumerable.Where(t.ToString(), c => char.IsDigit(c) || c == '-'))),
                out int n)) return n;
            return null;
        }

        private static bool? SafeBool(JToken t)
        {
            if (t == null || t.Type == JTokenType.Null) return null;
            if (t.Type == JTokenType.Boolean) return (bool)t;
            var s = t.ToString().Trim().ToLowerInvariant();
            if (s == "true" || s == "1") return true;
            if (s == "false" || s == "0" || s == "hidden") return false;
            return null;
        }
    }
}
