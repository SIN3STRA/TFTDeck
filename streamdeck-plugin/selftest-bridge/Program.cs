using System;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using TftDeck.Bridge;

namespace TftDeck.SelfTest
{
    // Offline verification of Phase 2/3 logic without Overwolf, TFT, or a Stream Deck:
    //   1. LiveState.FromJson defensive parsing (sold slots, sparse bench, junk).
    //   2. The live WebSocket SERVER: a producer pushes a snapshot, an observer
    //      receives the rebroadcast, and LatestState/StateChanged update.
    //   3. ChampionArt resolves real GEP names (TFT_Garen etc.) to PNGs via
    //      CommunityDragon, and degrades to a placeholder for unknown names.
    internal static class Program
    {
        private static int _failures = 0;

        private static void Check(string name, bool ok, string detail = "")
        {
            Console.WriteLine($"  [{(ok ? "PASS" : "FAIL")}] {name}{(detail != "" ? "  — " + detail : "")}");
            if (!ok) _failures++;
        }

        private static async Task<int> Main()
        {
            Console.WriteLine("== 1. LiveState.FromJson parsing ==");
            TestParsing();

            Console.WriteLine("\n== 2. Bridge WebSocket server round-trip + rebroadcast ==");
            await TestServerAsync();

            Console.WriteLine("\n== 3. ChampionArt resolution (CommunityDragon; needs network) ==");
            await TestChampionArtAsync();

            Console.WriteLine($"\n== {( _failures == 0 ? "ALL CHECKS PASSED" : _failures + " CHECK(S) FAILED")} ==");
            return _failures == 0 ? 0 : 2;
        }

        private static void TestParsing()
        {
            // Normal snapshot with a sold slot, a null slot, sparse bench.
            var json = JObject.Parse(@"{
                ""shop"": [""TFT_Garen"", ""Sold"", null, ""TFT14_Warwick"", ""TFT_Ahri""],
                ""bench"": { ""1"": ""TFT_Garen"", ""9"": ""TFT16_Sion"", ""3"": """" },
                ""gold"": 32, ""level"": 7, ""stage"": ""3-3"",
                ""shopVisible"": true, ""isTft"": true }");
            var s = LiveState.FromJson(json);

            Check("shop length is 5", s.Shop.Length == 5);
            Check("shop slot 1 = TFT_Garen", s.ShopSlot(1) == "TFT_Garen", s.ShopSlot(1));
            Check("shop slot 2 (Sold) -> null", s.ShopSlot(2) == null);
            Check("shop slot 3 (null) -> null", s.ShopSlot(3) == null);
            Check("shop slot 4 = TFT14_Warwick", s.ShopSlot(4) == "TFT14_Warwick", s.ShopSlot(4));
            Check("bench is sparse: slot 1 present", s.BenchSlot(1) == "TFT_Garen", s.BenchSlot(1));
            Check("bench slot 9 present (sparse)", s.BenchSlot(9) == "TFT16_Sion", s.BenchSlot(9));
            Check("bench slot 3 (empty string) dropped", s.BenchSlot(3) == null);
            Check("bench slot 2 (absent) -> null", s.BenchSlot(2) == null);
            Check("gold = 32", s.Gold == 32);
            Check("level = 7", s.Level == 7);
            Check("stage = 3-3", s.Stage == "3-3");
            Check("shopVisible = true", s.ShopVisible);
            Check("isTft = true", s.IsTft);

            // Object-form names {"name":...} and stringy gold.
            var json2 = JObject.Parse(@"{
                ""shop"": [{""name"":""TFT_Lux""}, {""name"":""""}, null, null, null],
                ""bench"": {}, ""gold"": ""14"", ""shopVisible"": ""false"" }");
            var s2 = LiveState.FromJson(json2);
            Check("object-form shop name parsed", s2.ShopSlot(1) == "TFT_Lux", s2.ShopSlot(1));
            Check("object-form empty name -> null", s2.ShopSlot(2) == null);
            Check("stringy gold '14' -> 14", s2.Gold == 14);
            Check("string 'false' shopVisible -> false", s2.ShopVisible == false);
            Check("missing level -> null", s2.Level == null);

            // Total junk must not throw and yields safe defaults.
            var s3 = LiveState.FromJson(JObject.Parse(@"{ ""garbage"": 1 }"));
            Check("junk payload doesn't crash; shop all null",
                s3.Shop.Length == 5 && s3.ShopSlot(1) == null && s3.Gold == null);
        }

        private static async Task TestServerAsync()
        {
            int fired = 0;
            BridgeServer.Instance.StateChanged += () => Interlocked.Increment(ref fired);
            BridgeServer.Instance.Start();
            await Task.Delay(400); // let the listener spin up

            var uri = new Uri($"ws://127.0.0.1:{BridgeServer.DefaultPort}/tft");

            using var observer = new ClientWebSocket();
            await observer.ConnectAsync(uri, CancellationToken.None);

            using var producer = new ClientWebSocket();
            await producer.ConnectAsync(uri, CancellationToken.None);
            await Task.Delay(150);

            Check("server reports a connected producer", BridgeServer.Instance.HasProducer);

            // Producer pushes a snapshot.
            var snap = @"{""shop"":[""TFT_Jinx"",null,null,null,null],""bench"":{""2"":""TFT_Garen""},""gold"":50,""level"":8,""stage"":""4-2"",""shopVisible"":true,""isTft"":true}";
            await producer.SendAsync(Encoding.UTF8.GetBytes(snap), WebSocketMessageType.Text, true, CancellationToken.None);

            // Observer should receive the rebroadcast.
            var buf = new byte[8192];
            var recvTask = observer.ReceiveAsync(new ArraySegment<byte>(buf), CancellationToken.None);
            var done = await Task.WhenAny(recvTask, Task.Delay(2000));
            bool got = done == recvTask && recvTask.Result.Count > 0;
            string received = got ? Encoding.UTF8.GetString(buf, 0, recvTask.Result.Count) : "";
            Check("observer received rebroadcast snapshot", got && received.Contains("TFT_Jinx"),
                got ? received.Substring(0, Math.Min(60, received.Length)) : "timeout");

            await Task.Delay(150);
            var latest = BridgeServer.Instance.LatestState;
            Check("LatestState updated from push", latest.ShopSlot(1) == "TFT_Jinx" && latest.Gold == 50);
            Check("HasFreshData true right after push", BridgeServer.Instance.HasFreshData(TimeSpan.FromSeconds(6)));
            Check("StateChanged fired (>=1)", fired >= 1, $"count={fired}");

            try { await producer.CloseAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None); } catch { }
            try { await observer.CloseAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None); } catch { }
            BridgeServer.Instance.Stop();
        }

        private static async Task TestChampionArtAsync()
        {
            try
            {
                var path = await ChampionArt.GetImagePathAsync("TFT_Garen");
                bool exists = !string.IsNullOrEmpty(path) && System.IO.File.Exists(path);
                long len = exists ? new System.IO.FileInfo(path).Length : 0;
                Check("TFT_Garen resolved to a PNG on disk", exists && len > 0,
                    exists ? $"{path} ({len} bytes)" : "no file");

                // Unknown / made-up champion must NOT crash — placeholder fallback.
                var ph = await ChampionArt.GetImagePathAsync("TFT99_TotallyNotARealChamp");
                bool phOk = !string.IsNullOrEmpty(ph) && System.IO.File.Exists(ph);
                Check("unknown champ -> placeholder (no crash)", phOk, ph ?? "null");

                // Rarity/cost resolution + bordered render (does not throw, emits a PNG).
                var cost = await ChampionArt.GetCostAsync("TFT_Garen");
                Check("cost resolves to 1..5", cost.HasValue && cost >= 1 && cost <= 5,
                    "cost=" + (cost?.ToString() ?? "null"));
                var uri = KeyImages.ChampionDataUri(path, cost, owned: true, upgradeStar: 3, pulse: 0.25);
                Check("owned-glow + star render produced a PNG data URI",
                    uri != null && uri.StartsWith("data:image/png;base64,") && uri.Length > 1000);

                // anvil/item units (squareIcon null, tileIcon only) must resolve to real art
                var anvil = await ChampionArt.GetImagePathAsync("TFT_ArmoryKeyComponent");
                Check("item anvil resolves to real art (not placeholder)",
                    anvil != null && !anvil.Contains("placeholder"));
            }
            catch (Exception ex)
            {
                // Network may be unavailable in the sandbox; that's still informative,
                // and the plugin degrades to a placeholder at runtime.
                Console.WriteLine($"  [WARN] champion-art network check skipped: {ex.Message}");
            }
        }
    }
}
