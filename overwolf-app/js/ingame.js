/*
 * ingame.js — renders the latest normalized snapshot in the visible window.
 *
 * It reads state from the background window (the controller) and repaints on
 * 'tftlivedeck:update' events, with a slow poll as a safety net. This window is
 * the Phase 1 success check: it shows the 5 shop champions, bench champions,
 * gold, level, and stage updating live.
 */

(function () {
  'use strict';

  var bg = null;

  function getBg() {
    return new Promise(function (resolve) {
      if (bg) return resolve(bg);
      overwolf.windows.getMainWindow(); // ensure main window exists
      var w = overwolf.windows.getMainWindow ? overwolf.windows.getMainWindow() : null;
      // getMainWindow returns the background window's `window` object directly.
      bg = w;
      resolve(bg);
    });
  }

  function text(id, value) {
    var el = document.getElementById(id);
    if (el) el.textContent = (value === null || value === undefined) ? '–' : value;
  }

  function render(state) {
    if (!state) return;
    var snap = state.snapshot;

    text('bridge', 'bridge: ' + (state.bridgeConnected ? 'connected' : 'disconnected'));
    document.getElementById('bridge').className =
      'status ' + (state.bridgeConnected ? 'ok' : 'bad');

    // Log
    var log = document.getElementById('log');
    if (log) log.textContent = (state.log || []).slice(-40).join('\n');

    if (!snap) {
      text('gold', '–'); text('level', '–'); text('stage', '–'); text('shopvis', '–');
      renderShop([null, null, null, null, null]);
      renderBench({});
      return;
    }

    text('gold', snap.gold);
    text('level', snap.level);
    text('stage', snap.stage);
    text('shopvis', snap.shopVisible ? 'visible' : 'hidden');
    renderShop(snap.shop || []);
    renderBench(snap.bench || {});
  }

  function renderShop(shop) {
    var ol = document.getElementById('shop');
    if (!ol) return;
    ol.innerHTML = '';
    for (var i = 0; i < 5; i++) {
      var name = shop[i];
      var li = document.createElement('li');
      li.className = 'cell' + (name ? '' : ' empty');
      li.innerHTML = '<span class="slot">' + (i + 1) + '</span>' +
        '<span class="name">' + (name || '—') + '</span>';
      ol.appendChild(li);
    }
  }

  function renderBench(bench) {
    var ul = document.getElementById('bench');
    if (!ul) return;
    ul.innerHTML = '';
    var slots = Object.keys(bench).sort(function (a, b) { return (+a) - (+b); });
    if (slots.length === 0) {
      var li = document.createElement('li');
      li.className = 'cell empty';
      li.innerHTML = '<span class="name">— empty —</span>';
      ul.appendChild(li);
      return;
    }
    slots.forEach(function (s) {
      var li = document.createElement('li');
      li.className = 'cell';
      li.innerHTML = '<span class="slot">' + s + '</span>' +
        '<span class="name">' + bench[s] + '</span>';
      ul.appendChild(li);
    });
  }

  function tick() {
    getBg().then(function (w) {
      if (w && w.TFTLiveDeck) render(w.TFTLiveDeck.getState());
    });
  }

  window.addEventListener('tftlivedeck:update', tick);
  // Safety-net poll (covers cross-window event delivery quirks).
  setInterval(tick, 1000);
  tick();
})();
