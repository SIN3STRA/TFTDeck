/*
 * bridge.js — the local bridge CLIENT.
 *
 * ARCHITECTURE NOTE (important):
 *   The original design called for the Overwolf app to *host* a WebSocket server.
 *   Overwolf cannot do that: overwolf.web.server is HTTP-only, and
 *   overwolf.web.websocket / native WebSocket are CLIENT-only. So we invert the
 *   two TCP roles WITHOUT changing the data flow:
 *
 *       TFT -> GEP -> Overwolf app -> [WS push] -> Stream Deck plugin -> keys
 *
 *   The Stream Deck plugin hosts a tiny WebSocket SERVER on 127.0.0.1, and this
 *   module is the CLIENT that connects to it and pushes every normalized snapshot.
 *   Everything stays on loopback; no data ever leaves the machine.
 *
 * We use the native browser WebSocket (Overwolf's own docs recommend native JS
 * WebSockets where possible). It connects to ws://127.0.0.1:<port>.
 */

(function (global) {
  'use strict';

  var DEFAULT_PORT = 49321; // loopback bridge port (matches the SD plugin server)
  var url = 'ws://127.0.0.1:' + DEFAULT_PORT + '/tft';

  var ws = null;
  var connected = false;
  var reconnectTimer = null;
  var lastSnapshot = null;
  var onStatus = function () {};

  function log() {
    var args = Array.prototype.slice.call(arguments);
    console.log.apply(console, ['[Bridge]'].concat(args));
  }

  function setStatus(s) {
    try { onStatus(s, connected); } catch (e) { /* ignore */ }
  }

  function connect() {
    if (ws && (ws.readyState === WebSocket.OPEN || ws.readyState === WebSocket.CONNECTING)) {
      return;
    }
    try {
      ws = new WebSocket(url);
    } catch (e) {
      log('construct failed', e);
      scheduleReconnect();
      return;
    }

    ws.onopen = function () {
      connected = true;
      log('connected to', url);
      setStatus('connected');
      // Push the latest snapshot immediately so a freshly-(re)connected plugin
      // gets current state without waiting for the next GEP update.
      if (lastSnapshot) sendRaw(lastSnapshot);
    };

    ws.onclose = function () {
      connected = false;
      log('disconnected');
      setStatus('disconnected');
      scheduleReconnect();
    };

    ws.onerror = function () {
      // onclose will follow; keep it quiet to avoid log spam while the plugin
      // (server) is not running yet.
      setStatus('error');
    };

    ws.onmessage = function (evt) {
      // The plugin may send a hello/ack; we don't require anything from it.
      log('recv', evt.data);
    };
  }

  function scheduleReconnect() {
    if (reconnectTimer) return;
    reconnectTimer = setTimeout(function () {
      reconnectTimer = null;
      connect();
    }, 2000);
  }

  function sendRaw(snapshot) {
    if (!ws || ws.readyState !== WebSocket.OPEN) return false;
    try {
      ws.send(JSON.stringify(snapshot));
      return true;
    } catch (e) {
      log('send failed', e);
      return false;
    }
  }

  // Public: push a normalized snapshot. We always cache it so a reconnect can
  // replay the latest state.
  function push(snapshot) {
    lastSnapshot = snapshot;
    sendRaw(snapshot);
  }

  global.Bridge = {
    init: function (opts) {
      opts = opts || {};
      if (typeof opts.port === 'number') {
        url = 'ws://127.0.0.1:' + opts.port + '/tft';
      }
      if (opts.onStatus) onStatus = opts.onStatus;
    },
    connect: connect,
    push: push,
    isConnected: function () { return connected; },
    url: function () { return url; }
  };

})(window);
