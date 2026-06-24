using System;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace TftDeck.MockProducer
{
    // Drives the Stream Deck plugin WITHOUT a live game or Node. Connects to the
    // plugin's local bridge (ws://127.0.0.1:49321/tft) and pushes a scripted game
    // that exercises rarity frames, the board-match badge, and the tier-up pulse.
    //
    //   Run the Stream Deck plugin (it hosts the bridge), then:
    //     cd streamdeck-plugin\mock-producer
    //     dotnet run                      (optional: dotnet run -- 49321 2500)
    internal static class Program
    {
        // Each frame is the normalized wire contract the Overwolf app would send.
        private static readonly string[] Frames =
        {
            // own nothing -> shop keys are plain rarity-framed art
            @"{""shop"":[""TFT_Garen"",""TFT14_Warwick"",""TFT16_Sion"",""TFT_Ahri"",""TFT_Blitzcrank""],
               ""bench"":{},""benchStars"":{},""owned"":[],""tierUp"":{},
               ""gold"":2,""level"":3,""stage"":""1-3"",""streak"":null,""damageDealt"":4200,""shopVisible"":true,""isTft"":true}",

            // own 1 Garen (2-star on bench) -> shop Garen glows; bench shows 2 star pips; W1
            @"{""shop"":[""TFT_Garen"",""Sold"",""TFT16_Sion"",""TFT_Ahri"",""TFT_Blitzcrank""],
               ""bench"":{""1"":""TFT14_Warwick""},""benchStars"":{""1"":2},""owned"":[""TFT_Garen""],""tierUp"":{},
               ""gold"":1,""level"":4,""stage"":""2-1"",""streak"":{""type"":""win"",""count"":1},""damageDealt"":4200,""shopVisible"":true,""isTft"":true}",

            // own 2 Garen -> shop Garen glows AND shows a SILVER star (buying = 2-star); W2
            @"{""shop"":[""TFT_Garen"",""TFT_Ezreal"",""TFT16_Sion"",""TFT_Ahri"",""TFT_Vi""],
               ""bench"":{""1"":""TFT14_Warwick"",""2"":""TFT_Garen""},""benchStars"":{""1"":2,""2"":1},
               ""owned"":[""TFT_Garen"",""TFT16_Sion""],""tierUp"":{""TFT_Garen"":2},
               ""gold"":6,""level"":5,""stage"":""2-3"",""streak"":{""type"":""win"",""count"":2},""damageDealt"":4200,""shopVisible"":true,""isTft"":true}",

            // shop hidden (carousel) -> keys blank, glow/star clear; loss streak begins L1
            @"{""shop"":[null,null,null,null,null],
               ""bench"":{""1"":""TFT14_Warwick"",""2"":""TFT_Garen"",""9"":""TFT16_Sion""},""benchStars"":{""1"":2,""2"":1,""9"":3},
               ""owned"":[""TFT_Garen"",""TFT16_Sion""],""tierUp"":{},
               ""gold"":22,""level"":6,""stage"":""3-2"",""streak"":{""type"":""loss"",""count"":1},""damageDealt"":0,""shopVisible"":false,""isTft"":true}",

            // own 2 two-star Jinx (+2 one-star) -> shop Jinx shows a GOLD star (3-star); L2
            @"{""shop"":[""TFT_Jinx"",""TFT_Lux"",""TFT_Garen"",""TFT_Ahri"",""TFT_Vi""],
               ""bench"":{""1"":""TFT14_Warwick"",""3"":""TFT_Jinx""},""benchStars"":{""1"":2,""3"":2},
               ""owned"":[""TFT_Garen"",""TFT16_Sion"",""TFT_Jinx""],""tierUp"":{""TFT_Jinx"":3,""TFT_Garen"":2},
               ""gold"":50,""level"":7,""stage"":""4-2"",""streak"":{""type"":""loss"",""count"":2},""damageDealt"":4200,""shopVisible"":true,""isTft"":true}",
        };

        private static async Task Main(string[] args)
        {
            int port = args.Length > 0 && int.TryParse(args[0], out var p) ? p : 49321;
            int intervalMs = args.Length > 1 && int.TryParse(args[1], out var iv) ? iv : 2500;
            var uri = new Uri($"ws://127.0.0.1:{port}/tft");

            Console.WriteLine($"[mock] target {uri}, a frame every {intervalMs}ms. Ctrl+C to stop.");

            while (true)
            {
                try
                {
                    using var ws = new ClientWebSocket();
                    await ws.ConnectAsync(uri, CancellationToken.None);
                    Console.WriteLine("[mock] connected. Pushing frames…");
                    await Send(ws, @"{""hello"":""mock-producer"",""role"":""producer""}");

                    int i = 0;
                    while (ws.State == WebSocketState.Open)
                    {
                        var frame = Frames[i % Frames.Length].Replace("\r", "").Replace("\n", "");
                        await Send(ws, frame);
                        i++;
                        Console.WriteLine($"[mock] frame {i} (cycle pos {((i - 1) % Frames.Length) + 1}/{Frames.Length})");
                        await Task.Delay(intervalMs);
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[mock] {ex.Message} — is the Stream Deck plugin running? retrying in 2s");
                    await Task.Delay(2000);
                }
            }
        }

        private static Task Send(ClientWebSocket ws, string text) =>
            ws.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, true, CancellationToken.None);
    }
}
