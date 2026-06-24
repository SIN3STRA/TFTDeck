/*
 * background.js — the app controller (runs in the hidden background window).
 *
 * Wires three things together:
 *   - Game detection: open the in-game window and start GEP when a LoL-family
 *     game (which includes TFT) is running; stop when it closes.
 *   - GEP: subscribe to store/bench/me/match_info and receive normalized
 *     snapshots (see gep.js — augments is never requested).
 *   - Bridge: push every snapshot to the Stream Deck plugin's local WS server.
 *
 * The latest snapshot is also stored on the window so the visible in-game window
 * can render it (Phase 1 success check: a visible window + console show the live
 * shop/bench/gold/stage).
 */

(function () {
  'use strict';

  // TFT's app-facing Overwolf game id is 21570 (215701 = TFT-PBE). LoL is 5426 and
  // is kept as a fallback. Overwolf scopes getRunningGameInfo/GEP to the ids the
  // manifest declares, so these MUST match the manifest's game_ids.
  var TFT_GAME_IDS = [21570, 215701, 5426];

  var state = {
    running: false,
    snapshot: null,
    bridgeConnected: false,
    log: []
  };

  // Expose to the in-game window via overwolf.windows.getMainWindow().
  window.TFTLiveDeck = {
    getState: function () { return state; },
    getSnapshot: function () { return state.snapshot; }
  };

  function pushLog(line) {
    var stamped = new Date().toLocaleTimeString() + '  ' + line;
    state.log.push(stamped);
    if (state.log.length > 200) state.log.shift();
    notifyIngame();
  }

  function notifyIngame() {
    // Fire a DOM event the in-game window listens for (same-process windows can
    // share the main window object; we also poll there as a fallback).
    window.dispatchEvent(new CustomEvent('tftlivedeck:update'));
  }

  // ---- GEP wiring ----
  GEP.init({
    onSnapshot: function (snap) {
      state.snapshot = snap;
      // Console line for the Phase 1 success check. Also dump the RAW match_info
      // game_mode so the log file alone tells us why isTft is true/false (no need
      // for the interactive DevTools console).
      var rawMi = (GEP.rawState() && GEP.rawState().match_info) || {};
      console.log('[Snapshot]',
        'tft=' + snap.isTft,
        'shopVisible=' + snap.shopVisible,
        'gold=' + snap.gold,
        'stage=' + snap.stage,
        'shop=' + JSON.stringify(snap.shop),
        'bench=' + JSON.stringify(snap.bench),
        'owned=' + JSON.stringify(snap.owned),
        'tierUp=' + JSON.stringify(snap.tierUp),
        'streak=' + JSON.stringify(snap.streak));

      // Push every snapshot to the bridge. We only ever subscribe to GEP once a
      // TFT/LoL game is detected, so the game-detection step is the real gate.
      // We do NOT gate on isTft here: match_info.game_mode is not reported
      // reliably (e.g. Set 17), which would otherwise block all pushes. The
      // isTft flag is still passed through in the payload for information.
      Bridge.push(snap);
      notifyIngame();
    },
    onLog: pushLog
  });

  // ---- Bridge wiring ----
  Bridge.init({
    port: 49321,
    onStatus: function (status, connected) {
      state.bridgeConnected = connected;
      pushLog('bridge: ' + status);
    }
  });
  Bridge.connect();

  // Heartbeat: GEP only emits on CHANGE, so during quiet phases (no reroll, gold
  // steady) no snapshot is sent for several seconds. Re-push the latest snapshot
  // every 2s so the plugin's freshness never lapses — otherwise keys flicker
  // between the live value and the "no data" state. Re-pushing identical data is
  // cheap: the plugin de-dupes by content and won't redraw a key that's unchanged.
  setInterval(function () {
    if (state.running && state.snapshot) Bridge.push(state.snapshot);
  }, 2000);

  // ---- Game detection ----
  function onGameInfo(info) {
    if (!info) return;
    var gameInfo = info.gameInfo || info;
    var isTftGame = gameInfo && TFT_GAME_IDS.indexOf(gameInfo.classId) !== -1;
    var isRunning = gameInfo && gameInfo.isRunning;

    if (isTftGame && isRunning && !state.running) {
      state.running = true;
      pushLog('TFT/LoL game detected (classId ' + gameInfo.classId + ') — subscribing to GEP');
      openIngameWindow();
      GEP.subscribe();
    } else if ((!isTftGame || !isRunning) && state.running) {
      state.running = false;
      pushLog('game closed — unsubscribing from GEP');
      GEP.unsubscribe();
      state.snapshot = null;
      notifyIngame();
    }
  }

  function openIngameWindow() {
    overwolf.windows.obtainDeclaredWindow('ingame', function (result) {
      if (result && result.success && result.window) {
        overwolf.windows.restore(result.window.id, function () {});
      }
    });
  }

  // Re-open the overlay any time the user clicks the app's icon in the Overwolf
  // dock (or otherwise re-launches it) — handy if they closed the window mid-game.
  overwolf.extensions.onAppLaunchTriggered.addListener(function () {
    pushLog('app icon clicked — reopening overlay');
    openIngameWindow();
  });

  // React to game launch/close and seed current state on app start.
  overwolf.games.onGameInfoUpdated.addListener(function (info) {
    var gi = info && info.gameInfo;
    console.log('[Game] onGameInfoUpdated:',
      'classId=' + (gi && gi.classId),
      'isRunning=' + (gi && gi.isRunning),
      'title=' + (gi && gi.title));
    onGameInfo(info);
  });
  overwolf.games.getRunningGameInfo(function (gameInfo) {
    console.log('[Game] getRunningGameInfo at startup:',
      gameInfo
        ? ('classId=' + gameInfo.classId + ' isRunning=' + gameInfo.isRunning + ' title=' + gameInfo.title)
        : 'null (no game running)');
    if (gameInfo && gameInfo.isRunning) onGameInfo({ gameInfo: gameInfo });
  });

  pushLog('background controller started; waiting for TFT…');
  console.log('[TFTLiveDeck] background controller ready. Required features:',
    GEP.REQUIRED_FEATURES.join(', '), '(augments intentionally omitted)');

})();
