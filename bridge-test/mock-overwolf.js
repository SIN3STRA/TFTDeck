/*
 * mock-overwolf.js — simulate the Overwolf app WITHOUT a live game.
 *
 * Connects to the plugin's WS server (same as the real Overwolf app) and pushes
 * a sequence of normalized snapshots that mimic a TFT game: shop rerolls, a buy
 * (slot goes to null/"Sold"), bench fills, gold/level/stage change, shop hide.
 *
 * Use this to exercise the WHOLE chain offline:
 *   1. Install + run the Stream Deck plugin (the server).
 *   2. Run `node mock-overwolf.js`  ← pretends to be Overwolf/TFT.
 *   3. Run `node test-client.js` in another terminal to watch the rebroadcast,
 *      and/or watch your Stream Deck keys update in real time (Phase 3).
 *
 *   Usage:  node mock-overwolf.js [port] [intervalMs]
 *
 * Champion names intentionally include varied set prefixes (TFT_, TFT14_, TFT16_)
 * to exercise the plugin's resilient name→art matcher.
 */

const WebSocket = require('ws');

const port = parseInt(process.argv[2] || '49321', 10);
const intervalMs = parseInt(process.argv[3] || '2500', 10);
const url = `ws://127.0.0.1:${port}/tft`;

// A scripted "game". Each frame is a full normalized snapshot (the contract).
//   board  = champions on your board (board-match badge on matching shop/bench keys)
//   tierUp = champions where buying a copy now completes a star upgrade (pulse)
const frames = [
  {
    shop: ['TFT_Garen', 'TFT14_Warwick', 'TFT16_Sion', 'TFT_Ahri', 'TFT_Blitzcrank'],
    bench: {}, board: [], tierUp: [],
    gold: 2, level: 2, stage: '1-3', shopVisible: true, isTft: true,
  },
  {
    // Garen now on the board -> shop Garen gets the board-match badge.
    shop: ['TFT_Garen', 'Sold', 'TFT16_Sion', 'TFT_Ahri', 'TFT_Blitzcrank'],
    bench: { '1': 'TFT14_Warwick' }, board: ['TFT_Garen'], tierUp: [],
    gold: 1, level: 2, stage: '2-1', shopVisible: true, isTft: true,
  },
  {
    // You hold 2 Garen (board + bench) -> buying the shop Garen would 2-star it: PULSE.
    shop: ['TFT_Garen', 'TFT_Ezreal', 'TFT16_Sion', 'TFT_Ahri', 'TFT_Vi'],
    bench: { '1': 'TFT14_Warwick', '2': 'TFT_Garen' },
    board: ['TFT_Garen', 'TFT16_Sion'], tierUp: ['TFT_Garen'],
    gold: 6, level: 3, stage: '2-3', shopVisible: true, isTft: true,
  },
  {
    // Sion also on board now; Garen still pulsing.
    shop: ['TFT_Garen', 'TFT_Ezreal', 'TFT16_Sion', 'TFT_Ahri', 'TFT_Vi'],
    bench: { '1': 'TFT14_Warwick', '2': 'TFT_Garen', '9': 'TFT_SomeUnknownSetChamp' },
    board: ['TFT_Garen', 'TFT16_Sion'], tierUp: ['TFT_Garen'],
    gold: 14, level: 4, stage: '3-1', shopVisible: true, isTft: true,
  },
  {
    // Shop hidden (carousel / between rounds): keys blank, badges/pulses clear.
    shop: [null, null, null, null, null],
    bench: { '1': 'TFT14_Warwick', '2': 'TFT_Garen', '9': 'TFT16_Sion' },
    board: ['TFT_Garen', 'TFT16_Sion'], tierUp: [],
    gold: 22, level: 5, stage: '3-2', shopVisible: false, isTft: true,
  },
  {
    // Jinx x2 on board -> shop Jinx pulses; Garen/Sion still board-matched.
    shop: ['TFT_Jinx', 'TFT_Lux', 'TFT_Garen', 'TFT_Ahri', 'TFT_Vi'],
    bench: { '1': 'TFT14_Warwick', '3': 'TFT_Jinx' },
    board: ['TFT_Garen', 'TFT16_Sion', 'TFT_Jinx'], tierUp: ['TFT_Jinx'],
    gold: 50, level: 7, stage: '4-2', shopVisible: true, isTft: true,
  },
];

function connect() {
  const ws = new WebSocket(url);
  let i = 0;
  let timer = null;

  ws.on('open', () => {
    console.log(`[mock] connected to ${url}; pushing a frame every ${intervalMs}ms`);
    ws.send(JSON.stringify({ hello: 'mock-overwolf', role: 'producer' }));
    timer = setInterval(() => {
      const frame = frames[i % frames.length];
      i++;
      ws.send(JSON.stringify(frame));
      console.log(`[mock] frame ${i}: stage=${frame.stage} gold=${frame.gold} shopVisible=${frame.shopVisible}`);
    }, intervalMs);
  });

  ws.on('close', () => {
    if (timer) clearInterval(timer);
    console.log('[mock] disconnected — retrying in 2s (is the plugin running?)');
    setTimeout(connect, 2000);
  });

  ws.on('error', (err) => console.log('[mock] socket error:', err.message));
}

connect();
