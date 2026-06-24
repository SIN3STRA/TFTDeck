/*
 * live-common.js — property inspector for the LIVE actions.
 *
 * Implements the Elgato Stream Deck PI websocket protocol directly (matching
 * pi/common.js) and persists a configurable list of fields. Each page sets:
 *
 *   window.LIVE_PI = { fields: ["slot", "buyOnPress", "coordSet", "clickDelayMs"] };
 *
 * (A single field name via window.LIVE_PI.field still works for the stat page.)
 *
 * For the shop/bench pages this also populates the #coordSet-list datalist from the
 * plugin's GLOBAL settings (the calibrated coordinate sets), so the buy-on-press
 * target uses the same sets the Calibrate/Click actions use.
 */
(function () {
  var websocket = null;
  var uuid = null;
  var actionInfo = {};
  var settings = {};

  var DEFAULT_SETS = ["1080p", "1440p", "4K"];

  function fields() {
    if (window.LIVE_PI && window.LIVE_PI.fields) return window.LIVE_PI.fields;
    if (window.LIVE_PI && window.LIVE_PI.field) return [window.LIVE_PI.field];
    return ["slot"];
  }

  window.connectElgatoStreamDeckSocket =
    function (inPort, inUUID, inRegisterEvent, inInfo, inActionInfo) {
      uuid = inUUID;
      try { actionInfo = JSON.parse(inActionInfo); } catch (e) { actionInfo = {}; }

      websocket = new WebSocket("ws://127.0.0.1:" + inPort);

      websocket.onopen = function () {
        websocket.send(JSON.stringify({ event: inRegisterEvent, uuid: inUUID }));
        settings = (actionInfo.payload && actionInfo.payload.settings) || {};
        populateSetList([]);
        loadIntoForm();
        // Pull global settings to list the existing calibrated coordinate sets.
        websocket.send(JSON.stringify({ event: "getGlobalSettings", context: uuid }));
      };

      websocket.onmessage = function (evt) {
        var data;
        try { data = JSON.parse(evt.data); } catch (e) { return; }
        if (data.event === "didReceiveSettings") {
          settings = (data.payload && data.payload.settings) || {};
          loadIntoForm();
        } else if (data.event === "didReceiveGlobalSettings") {
          var g = (data.payload && data.payload.settings) || {};
          populateSetList(g.sets ? Object.keys(g.sets) : []);
        }
      };
    };

  function populateSetList(existing) {
    var list = document.getElementById("coordSet-list");
    if (!list) return;
    var merged = ["(active)"].concat(DEFAULT_SETS);
    (existing || []).forEach(function (s) { if (merged.indexOf(s) === -1) merged.push(s); });
    list.innerHTML = merged.map(function (s) { return '<option value="' + s + '">'; }).join("");
  }

  function loadIntoForm() {
    fields().forEach(function (id) {
      var el = document.getElementById(id);
      if (!el) return;
      var v = settings[id];
      if (v === undefined || v === null) return;
      if (el.type === "checkbox") el.checked = (v === true || v === "true" || v === 1 || v === "1");
      else el.value = v;
    });
  }

  function save() {
    fields().forEach(function (id) {
      var el = document.getElementById(id);
      if (!el) return;
      settings[id] = (el.type === "checkbox") ? el.checked : el.value;
    });
    if (websocket) {
      websocket.send(JSON.stringify({ event: "setSettings", context: uuid, payload: settings }));
    }
  }

  document.addEventListener("DOMContentLoaded", function () {
    fields().forEach(function (id) {
      var el = document.getElementById(id);
      if (!el) return;
      el.addEventListener("change", save);
      el.addEventListener("blur", save);
    });
  });
})();
