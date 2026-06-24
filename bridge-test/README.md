# bridge-test — Phase 2 verification

Two tiny **local-only** Node clients for the TFTDeck bridge. Both connect to
the WebSocket **server hosted by the Stream Deck plugin** at
`ws://127.0.0.1:49321/tft`.

> Topology reminder: Overwolf can't host a WS server, so the **plugin is the
> server**. The Overwolf app, `test-client.js`, and `mock-overwolf.js` are all
> *clients*. The server rebroadcasts snapshots pushed by any producer to all
> connected clients, so the test client can observe what the Overwolf app sends.

## Setup

```bash
cd bridge-test
npm install        # installs the `ws` package
```

## `test-client.js` — watch live snapshots (the Phase 2 success check)

```bash
node test-client.js            # default port 49321
node test-client.js 49321      # explicit port
```

With the plugin running and you in a TFT game, it prints each normalized snapshot:

```
── 10:42:07 ────────────────────────────────────────
  tft=true  shopVisible=true  gold=32  level=7  stage=3-3
  shop : 1:TFT_Jinx  2:TFT_Lux  3:—  4:TFT_Ahri  5:TFT_Vi
  bench: 1:TFT14_Warwick  3:TFT_Jinx
```

## `mock-overwolf.js` — exercise the whole chain WITHOUT a live game

Pretends to be the Overwolf app and pushes a scripted "game" (rerolls, a buy, a
shop-hide, bench fills, gold/level/stage changes). Great for testing the plugin
keys (Phase 3) on your desk.

```bash
node mock-overwolf.js            # push a frame every 2.5s
node mock-overwolf.js 49321 1500 # custom port + interval(ms)
```

Run `mock-overwolf.js` and `test-client.js` together: the mock pushes, the plugin
server rebroadcasts, and the test client prints it — proving the wire format
round-trips. Your Stream Deck keys should also update on each frame.

## The wire contract

```json
{
  "shop": ["TFT_Jinx", "TFT_Lux", null, "TFT_Ahri", "TFT_Vi"],
  "bench": { "1": "TFT14_Warwick", "3": "TFT_Jinx" },
  "gold": 32, "level": 7, "stage": "3-3",
  "shopVisible": true, "isTft": true
}
```

`shop` is always length 5 (`null` = empty/sold/hidden). `bench` is sparse (only
filled slots). All loopback; nothing leaves the machine.
