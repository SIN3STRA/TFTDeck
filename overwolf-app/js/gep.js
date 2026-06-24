/*
 * gep.js — Overwolf Game Events Provider (GEP) subscription for TFT.
 *
 * Responsibilities:
 *   1. Subscribe to the TFT features we are allowed to use.
 *   2. Robustly (re)try setRequiredFeatures — this call frequently fails on the
 *      first attempts right after a game launches, so we retry until success.
 *   3. Listen to onInfoUpdates2 (live deltas) and onNewEvents (discrete events),
 *      and seed from getInfo() (full current snapshot) when the game is ready.
 *   4. Parse the payloads DEFENSIVELY — GEP delivers many values as
 *      strings-that-contain-JSON (sometimes double-encoded). We normalise them
 *      into a flat raw state object and hand a normalized snapshot to a callback.
 *
 * COMPLIANCE:
 *   - REQUIRED_FEATURES deliberately OMITS 'augments'. Overwolf's own docs warn
 *     that subscribing to augments violates Riot's ToS and is bannable. We never
 *     request it, store it, or display it.
 *   - This module only READS documented GEP info. No OCR, no memory reading.
 */

(function (global) {
  'use strict';

  // ---------------------------------------------------------------------------
  // The features we subscribe to. NEVER add 'augments' here.
  // 'board' = the champions the player has placed on their board (their actual
  // composition + star levels). Used to mirror board-match and tier-up — both of
  // which the GAME ITSELF already shows. Still no augments, no advice.
  // ---------------------------------------------------------------------------
  // 'roster' = player_status for all players (used for placement/health stats).
  var REQUIRED_FEATURES = ['store', 'bench', 'me', 'match_info', 'board', 'roster'];

  // Flat raw cache: rawState[category][key] = parsedValue.
  // e.g. rawState.store.shop_pieces, rawState.bench.bench_pieces,
  //      rawState.board.board_pieces, rawState.me.gold, rawState.match_info.round_type,
  //      rawState.roster.player_status
  var rawState = { store: {}, bench: {}, me: {}, match_info: {}, board: {}, roster: {} };

  var onSnapshot = function () {};   // set via GEP.init({ onSnapshot })
  var onLog = function () {};        // optional UI logger

  // Win/loss streak, accumulated across PvP rounds. round_outcome may not be emitted
  // in every build — if it's absent, streak just stays null.
  var streak = { type: null, count: 0 };
  var lastOutcomeHash = null;

  var retryTimer = null;
  var subscribed = false;

  function log() {
    var args = Array.prototype.slice.call(arguments);
    console.log.apply(console, ['[GEP]'].concat(args));
    try { onLog(args.join(' ')); } catch (e) { /* ignore */ }
  }

  // ---------------------------------------------------------------------------
  // Defensive parser: GEP values are frequently JSON encoded as a string, and
  // occasionally double-encoded. Recursively JSON.parse while it still looks like
  // serialized JSON. Returns the deepest successfully-parsed value, or the
  // original primitive (e.g. a bare "11" stays the string "11").
  // ---------------------------------------------------------------------------
  function deepParse(value) {
    var current = value;
    for (var i = 0; i < 4; i++) {
      if (typeof current !== 'string') break;
      var s = current.trim();
      // Only attempt to parse things that plausibly are JSON objects/arrays.
      if (s.length === 0) break;
      var c = s[0];
      if (c !== '{' && c !== '[') break;
      try {
        current = JSON.parse(s);
      } catch (e) {
        break;
      }
    }
    return current;
  }

  // Merge one GEP "info" blob into rawState. The blob is keyed by category, e.g.
  //   { match_info: { round_type: "{...}" }, me: { gold: "5" } }
  // getInfo() returns the same shape under res. Some builds nest single keys.
  // ---------------------------------------------------------------------------
  // COMPLIANCE: augment scrubbing.
  // We never subscribe to the 'augments' feature. However, the TFT 'me' feature
  // delivers augment data UNINVITED (e.g. me.picked_augment, a nested
  // augment_1/2/3 block). To honour "do not use/store/display augments", we strip
  // every augment-named key at ingestion, so augment data is never retained in
  // rawState, never normalized, and never pushed to the bridge.
  // ---------------------------------------------------------------------------
  function isAugmentKey(key) {
    return /augment/i.test(String(key));
  }

  function stripAugments(value) {
    if (value && typeof value === 'object') {
      if (Array.isArray(value)) {
        value.forEach(stripAugments);
      } else {
        Object.keys(value).forEach(function (k) {
          if (isAugmentKey(k)) delete value[k];
          else stripAugments(value[k]);
        });
      }
    }
    return value;
  }

  function ingestInfo(info) {
    if (!info || typeof info !== 'object') return;

    Object.keys(info).forEach(function (category) {
      if (isAugmentKey(category)) return; // never store an augments category
      var bucket = info[category];
      if (!bucket || typeof bucket !== 'object') return;
      if (!rawState[category]) rawState[category] = {};
      Object.keys(bucket).forEach(function (key) {
        if (isAugmentKey(key)) return; // drop augment info keys outright
        rawState[category][key] = stripAugments(deepParse(bucket[key]));
      });
    });
  }

  // ---------------------------------------------------------------------------
  // Normalisation: turn rawState into the wire contract the bridge broadcasts.
  //   { shop: [name|null x5], bench: { slot: name, ... }, gold: int,
  //     level: int, stage: "3-3", shopVisible: bool, isTft: bool }
  // ---------------------------------------------------------------------------
  function normalize() {
    var boardUnits = readUnits(rawState.board && rawState.board.board_pieces);
    var benchUnits = readUnits(rawState.bench && rawState.bench.bench_pieces);
    return {
      shop: readShop(),
      bench: readBench(),
      gold: readGold(),
      level: readLevel(),
      stage: readStage(),
      shopVisible: readShopVisible(),
      isTft: readIsTft(),
      // Champions you already OWN (anywhere on board or bench). A shop key for one of
      // these gets the "you have it" pulsing glow.
      owned: ownedNames(boardUnits, benchUnits),
      // Champions where buying a copy now completes a star upgrade, mapped to the
      // RESULTING star: 2 (silver) or 3 (gold). Same combine the game itself shows.
      tierUp: computeTierUp(boardUnits, benchUnits),
      // Star level (1/2/3) of each bench slot, for the bench keys' star indicator.
      benchStars: readBenchStars(),
      // Current win/loss streak (null if round_outcome isn't available).
      streak: updateStreak(),
      // Total damage your board dealt in the last combat (sum of local_player_damage).
      damageDealt: readDamage()
    };
  }

  // match_info.local_player_damage = { unit_0: { name, damage, level }, ... }.
  // Sum every unit's damage -> total your board dealt last fight. null if absent.
  function readDamage() {
    var d = deepParse(rawState.match_info && rawState.match_info.local_player_damage);
    if (!d || typeof d !== 'object') return null;
    var total = 0, any = false;
    Object.keys(d).forEach(function (k) {
      var u = deepParse(d[k]);
      var dmg = u && typeof u === 'object' ? u.damage : u;
      var n = parseInt(dmg, 10);
      if (!isNaN(n)) { total += n; any = true; }
    });
    return any ? total : null;
  }

  // Star level per bench slot: { "1": 2, "9": 1, ... }. bench_pieces has "level".
  function readBenchStars() {
    var pieces = deepParse(rawState.bench && rawState.bench.bench_pieces);
    var out = {};
    if (!pieces || typeof pieces !== 'object') return out;
    Object.keys(pieces).forEach(function (k) {
      var m = /slot_(\d+)/.exec(k);
      if (!m) return;
      var slot = deepParse(pieces[k]);
      if (!slot || typeof slot !== 'object' || !cleanName(slot.name)) return;
      var star = parseInt(slot.level || slot.star_level || slot.starLevel || '1', 10);
      if (isNaN(star) || star < 1) star = 1;
      out[m[1]] = star;
    });
    return out;
  }

  // Accumulate the win/loss streak from match_info.round_outcome, counting each PvP
  // round once (keyed on stage). Returns { type:"win"|"loss", count:N } or null.
  // The local player's name + tagline, e.g. { name:"SIN3STRA", tag:"9991" }.
  // Prefer me.summoner_name (always the local player); board_spectate changes when
  // you scout someone else's board, so it's only a fallback.
  function localPlayer() {
    var s = (rawState.me && rawState.me.summoner_name) ||
            (rawState.match_info && rawState.match_info.board_spectate) || '';
    var parts = String(s).split('#');
    return { name: (parts[0] || '').trim(), tag: (parts[1] || '').trim() };
  }

  // round_outcome is a per-player map { "<name>": { outcome:"victory|defeat",
  // tag_line:"9991" }, ... }. Find OUR entry and return 'win' | 'loss' | null.
  function localOutcome() {
    var ro = deepParse(rawState.match_info && rawState.match_info.round_outcome);
    if (!ro || typeof ro !== 'object') return null;
    var lp = localPlayer();
    var keys = Object.keys(ro);
    for (var i = 0; i < keys.length; i++) {
      var k = keys[i];
      var e = deepParse(ro[k]);
      if (!e || typeof e !== 'object') continue;
      var nameMatch = lp.name && k.toLowerCase() === lp.name.toLowerCase();
      var tagMatch = lp.tag && String(e.tag_line) === lp.tag;
      if (nameMatch || tagMatch) {
        var o = String(e.outcome || '').toLowerCase();
        if (o.indexOf('vict') !== -1 || o.indexOf('win') !== -1) return 'win';
        if (o.indexOf('def') !== -1 || o.indexOf('los') !== -1) return 'loss';
      }
    }
    return null;
  }

  function currentStreak() {
    return streak.type ? { type: streak.type, count: streak.count } : null;
  }

  // Count the local win/loss ONCE per new result set. round_outcome only changes
  // after a real player-combat round resolves — PvE / minion / carousel / augment
  // rounds don't update it, so they never affect the streak. We trigger on the
  // content of the map CHANGING (not on stage), which avoids re-counting the same
  // (stale) result during the next round's planning phase. A defensive PVP-name
  // guard skips anything explicitly labeled non-PVP.
  function updateStreak() {
    var mi = rawState.match_info || {};
    var ro = deepParse(mi.round_outcome);
    if (!ro || typeof ro !== 'object') return currentStreak();

    var hash = JSON.stringify(ro);
    if (hash === lastOutcomeHash) return currentStreak(); // no new result
    lastOutcomeHash = hash;

    var rt = deepParse(mi.round_type);
    var name = rt ? String(rt.name || '').toUpperCase() : '';
    if (name && name.indexOf('PVP') === -1) return currentStreak(); // explicit non-PVP

    var outcome = localOutcome();
    if (!outcome) return currentStreak();

    if (streak.type === outcome) streak.count += 1;
    else streak = { type: outcome, count: 1 };
    return currentStreak();
  }

  // Parse a *_pieces object into [{ name, star }]. Key names differ by feature:
  // bench uses "slot_1".."slot_9", board uses "cell_25" (hex cells). So we are
  // KEY-AGNOSTIC: parse every entry that has a champion name. Defensive: never throws.
  function readUnits(pieces) {
    pieces = deepParse(pieces);
    var out = [];
    if (!pieces || typeof pieces !== 'object') return out;
    Object.keys(pieces).forEach(function (k) {
      var slot = deepParse(pieces[k]);
      var name, star = 1;
      if (slot && typeof slot === 'object') {
        name = cleanName(slot.name);
        var s = parseInt(slot.level || slot.star_level || slot.starLevel ||
          slot.tier || slot.stars || slot.rank || '1', 10);
        if (!isNaN(s) && s >= 1) star = s;
      } else {
        name = cleanName(slot);
      }
      if (name) out.push({ name: name, star: star });
    });
    return out;
  }

  // Unique champion names owned anywhere (board + bench).
  function ownedNames(boardUnits, benchUnits) {
    var seen = {};
    var names = [];
    boardUnits.concat(benchUnits).forEach(function (u) {
      if (!seen[u.name]) { seen[u.name] = true; names.push(u.name); }
    });
    return names;
  }

  // A shop unit is always 1-star. Buying it completes a combine when you already hold
  // >= 2 one-star copies. If you ALSO hold >= 2 two-stars, that cascades to a 3-star.
  // Returns { name: 2 } (silver) or { name: 3 } (gold).
  function computeTierUp(boardUnits, benchUnits) {
    var ones = {}, twos = {};
    boardUnits.concat(benchUnits).forEach(function (u) {
      if (u.star === 1) ones[u.name] = (ones[u.name] || 0) + 1;
      else if (u.star === 2) twos[u.name] = (twos[u.name] || 0) + 1;
    });
    var out = {};
    Object.keys(ones).forEach(function (n) {
      if (ones[n] >= 2) out[n] = (twos[n] || 0) >= 2 ? 3 : 2;
    });
    return out;
  }

  // store.shop_pieces -> array of 5 (champion name | null). "Sold"/empty -> null.
  function readShop() {
    var pieces = rawState.store && rawState.store.shop_pieces;
    pieces = deepParse(pieces);
    var out = [null, null, null, null, null];
    if (!pieces || typeof pieces !== 'object') return out;
    for (var i = 1; i <= 5; i++) {
      var slot = pieces['slot_' + i];
      slot = deepParse(slot);
      var name = slot && typeof slot === 'object' ? slot.name : slot;
      out[i - 1] = cleanName(name);
    }
    return out;
  }

  // bench.bench_pieces -> { "1": name, "9": name, ... }. Slots are SPARSE: a slot
  // may be absent entirely (e.g. slot_9 present, slot_7/8 missing). Only emit
  // slots that have a real champion.
  function readBench() {
    var pieces = rawState.bench && rawState.bench.bench_pieces;
    pieces = deepParse(pieces);
    var out = {};
    if (!pieces || typeof pieces !== 'object') return out;
    Object.keys(pieces).forEach(function (k) {
      var m = /slot_(\d+)/.exec(k);
      if (!m) return;
      var slotNum = m[1];
      var slot = deepParse(pieces[k]);
      var name = slot && typeof slot === 'object' ? slot.name : slot;
      var clean = cleanName(name);
      if (clean) out[slotNum] = clean;
    });
    return out;
  }

  // A champion "name" of "", "Sold", "EMPTY" or similar counts as no champion.
  function cleanName(name) {
    if (name === null || name === undefined) return null;
    if (typeof name !== 'string') name = String(name);
    var t = name.trim();
    if (t === '') return null;
    var low = t.toLowerCase();
    if (low === 'sold' || low === 'empty' || low === 'none') return null;
    return t;
  }

  // me.gold — usually a bare numeric string ("5"). Occasionally wrapped in JSON.
  function readGold() {
    var g = rawState.me && rawState.me.gold;
    return toInt(extractNumberLike(g, ['gold', 'value', 'amount']));
  }

  // me.xp -> { level, current_xp, xp_max }. We only surface level (no augments,
  // no win-rate, no advice — just the raw player level).
  function readLevel() {
    var me = rawState.me || {};

    // 1) documented shape: me.xp = { level, current_xp, xp_max }
    var xp = deepParse(me.xp);
    if (xp && typeof xp === 'object' && xp.level !== undefined) return toInt(xp.level);

    // 2) some builds nest player state under me.me
    var inner = deepParse(me.me);
    if (inner && typeof inner === 'object') {
      if (inner.level !== undefined) return toInt(inner.level);
      var ixp = deepParse(inner.xp);
      if (ixp && typeof ixp === 'object' && ixp.level !== undefined) return toInt(ixp.level);
    }

    // 3) flat me.level
    if (me.level !== undefined) return toInt(me.level);

    // 4) last resort: match_info sometimes carries the local player's level
    var mi = rawState.match_info || {};
    if (mi.level !== undefined) return toInt(mi.level);

    return null; // GEP simply isn't delivering level for this build
  }

  // match_info.round_type -> { stage: "3-3", name: "PVP", ... }. Surface stage.
  function readStage() {
    var rt = rawState.match_info && rawState.match_info.round_type;
    rt = deepParse(rt);
    if (rt && typeof rt === 'object' && rt.stage) return String(rt.stage);
    if (typeof rt === 'string' && rt) return rt;
    return null;
  }

  // store 'shop_visible' event payload sets this; default true if unknown.
  function readShopVisible() {
    var sv = rawState.store && rawState.store.shop_visible;
    if (sv === undefined || sv === null) return true;
    if (typeof sv === 'boolean') return sv;
    var s = String(sv).toLowerCase();
    return !(s === 'false' || s === '0' || s === 'hidden');
  }

  function readIsTft() {
    var gm = rawState.match_info && rawState.match_info.game_mode;
    gm = deepParse(gm);
    if (gm && typeof gm === 'object' && gm.game_mode) gm = gm.game_mode;
    if (typeof gm !== 'string') return false;
    return gm.toLowerCase().indexOf('tft') !== -1;
  }

  function extractNumberLike(v, keys) {
    v = deepParse(v);
    if (v && typeof v === 'object') {
      for (var i = 0; i < keys.length; i++) {
        if (v[keys[i]] !== undefined) return v[keys[i]];
      }
      return null;
    }
    return v;
  }

  function toInt(v) {
    if (v === null || v === undefined) return null;
    var n = parseInt(String(v).replace(/[^\d-]/g, ''), 10);
    return isNaN(n) ? null : n;
  }

  function emit() {
    var snap = normalize();
    try { onSnapshot(snap, rawState); } catch (e) { console.error('[GEP] onSnapshot error', e); }
  }

  // ---------------------------------------------------------------------------
  // Subscription lifecycle
  // ---------------------------------------------------------------------------
  function setRequiredFeatures() {
    if (!global.overwolf || !overwolf.games || !overwolf.games.events) {
      log('overwolf.games.events not available yet; retrying in 2s');
      retryTimer = setTimeout(setRequiredFeatures, 2000);
      return;
    }

    overwolf.games.events.setRequiredFeatures(REQUIRED_FEATURES, function (info) {
      if (!info || info.success === false) {
        // VERY common on the first attempts right after launch. Keep trying.
        log('setRequiredFeatures failed, retrying in 2s:', JSON.stringify(info));
        retryTimer = setTimeout(setRequiredFeatures, 2000);
        return;
      }
      log('setRequiredFeatures OK:', JSON.stringify(info.supportedFeatures || REQUIRED_FEATURES));
      seedFromGetInfo();
    });
  }

  function seedFromGetInfo() {
    overwolf.games.events.getInfo(function (data) {
      if (data && data.success && data.res) {
        log('getInfo seed OK');
        ingestInfo(data.res);
        emit();
      } else {
        log('getInfo not ready yet:', JSON.stringify(data));
      }
    });
  }

  function onInfoUpdates2(event) {
    // event = { feature: 'store', info: { store: { shop_pieces: "..." } } }
    if (event && event.info) {
      ingestInfo(event.info);
      emit();
    }
  }

  function onNewEvents(eventsPayload) {
    // Discrete events (e.g. shop_visible, match_start/end). We mainly use
    // shop_visible; route any data into rawState too.
    if (!eventsPayload || !eventsPayload.events) return;
    eventsPayload.events.forEach(function (ev) {
      var name = ev && ev.name;
      var data = ev && ev.data;
      if (name === 'shop_visible') {
        rawState.store.shop_visible = data;
      } else if (name === 'match_start' || name === 'matchStart') {
        log('match_start');
      } else if (name === 'match_end' || name === 'matchEnd') {
        log('match_end — clearing live state');
        rawState = { store: {}, bench: {}, me: {}, match_info: rawState.match_info, board: {}, roster: {} };
        streak = { type: null, count: 0 }; lastOutcomeHash = null;
      }
      console.log('[GEP] event', name, JSON.stringify(data));
    });
    emit();
  }

  function subscribe() {
    if (subscribed) return;
    subscribed = true;
    overwolf.games.events.onInfoUpdates2.removeListener(onInfoUpdates2);
    overwolf.games.events.onInfoUpdates2.addListener(onInfoUpdates2);
    overwolf.games.events.onNewEvents.removeListener(onNewEvents);
    overwolf.games.events.onNewEvents.addListener(onNewEvents);
    log('listeners attached');
    setRequiredFeatures();
  }

  function unsubscribe() {
    if (!subscribed) return;
    subscribed = false;
    if (retryTimer) { clearTimeout(retryTimer); retryTimer = null; }
    try {
      overwolf.games.events.onInfoUpdates2.removeListener(onInfoUpdates2);
      overwolf.games.events.onNewEvents.removeListener(onNewEvents);
    } catch (e) { /* ignore */ }
    rawState = { store: {}, bench: {}, me: {}, match_info: {}, board: {}, roster: {} };
    streak = { type: null, count: 0 }; lastOutcomeHash = null;
    log('unsubscribed');
  }

  global.GEP = {
    init: function (opts) {
      opts = opts || {};
      if (opts.onSnapshot) onSnapshot = opts.onSnapshot;
      if (opts.onLog) onLog = opts.onLog;
    },
    subscribe: subscribe,
    unsubscribe: unsubscribe,
    snapshot: normalize,
    rawState: function () { return rawState; },
    REQUIRED_FEATURES: REQUIRED_FEATURES
  };

})(window);
