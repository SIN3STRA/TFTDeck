/*
 * test-client.js — Phase 2 success check.
 *
 * Connects to the local bridge (the WebSocket SERVER hosted by the Stream Deck
 * plugin) and prints every normalized snapshot it receives. The plugin server
 * rebroadcasts snapshots pushed by the Overwolf app to all connected clients, so
 * running this while you're in a TFT game prints the live state as it changes.
 *
 *   Usage:  npm install   (once)
 *           node test-client.js [port]
 *
 * Default port 49321 must match the plugin server and the Overwolf app's
 * bridge.js. Loopback only — this never talks to anything but 127.0.0.1.
 */

const WebSocket = require('ws');

const port = parseInt(process.argv[2] || '49321', 10);
const url = `ws://127.0.0.1:${port}/tft`;

console.log(`[test-client] connecting to ${url} …`);

function connect() {
  const ws = new WebSocket(url);

  ws.on('open', () => {
    console.log('[test-client] connected. Waiting for snapshots…\n');
    // Identify ourselves as a passive observer (the server ignores this, but it
    // documents intent and is handy when reading server logs).
    ws.send(JSON.stringify({ hello: 'test-client', role: 'observer' }));
  });

  ws.on('message', (data) => {
    let snap;
    try {
      snap = JSON.parse(data.toString());
    } catch (e) {
      console.log('[test-client] non-JSON message:', data.toString());
      return;
    }
    printSnapshot(snap);
  });

  ws.on('close', () => {
    console.log('[test-client] disconnected — retrying in 2s (is the plugin running?)');
    setTimeout(connect, 2000);
  });

  ws.on('error', (err) => {
    // 'close' will follow; keep this terse.
    console.log('[test-client] socket error:', err.message);
  });
}

function printSnapshot(s) {
  if (s.hello || s.event) {
    // server hello/ack, not a snapshot
    console.log('[test-client] server says:', JSON.stringify(s));
    return;
  }
  const ts = new Date().toLocaleTimeString();
  const shop = (s.shop || []).map((n, i) => `${i + 1}:${n || '—'}`).join('  ');
  const bench = Object.keys(s.bench || {})
    .sort((a, b) => a - b)
    .map((k) => `${k}:${s.bench[k]}`)
    .join('  ') || '(empty)';
  console.log(`── ${ts} ${'─'.repeat(40)}`);
  console.log(`  tft=${s.isTft}  shopVisible=${s.shopVisible}  gold=${s.gold}  level=${s.level}  stage=${s.stage}`);
  console.log(`  shop : ${shop}`);
  console.log(`  bench: ${bench}`);
  console.log(`  owned : ${(s.owned || []).join(', ') || '(none)'}`);
  console.log(`  tierUp: ${JSON.stringify(s.tierUp || {})}`);
}

connect();
