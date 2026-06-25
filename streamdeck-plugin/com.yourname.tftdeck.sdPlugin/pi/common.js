/*
 * Self-contained property-inspector logic implementing the Elgato Stream Deck
 * websocket protocol directly (no sdpi framework file is assumed to exist).
 *
 * Each HTML page defines `window.PI_CONFIG` before loading this script:
 *   {
 *     fields: ["coordSet", "slotName", "clickDelayMs"],  // input ids present on the page
 *     includeActiveOption: true                          // add "(active)" to the set list
 *   }
 *
 * Stream Deck calls connectElgatoStreamDeckSocket(...) as the entry point.
 */

// ---- The slot vocabulary. Add "Bench 7".."Bench 9" here later -- one place. -------
const SLOTS = [
  "Shop 1", "Shop 2", "Shop 3", "Shop 4", "Shop 5",
  "Bench 1", "Bench 2", "Bench 3", "Bench 4", "Bench 5",
  "Bench 6", "Bench 7", "Bench 8", "Bench 9",
  // Calibrated-click macro targets (Buy XP / Reroll / Sell / Deploy are hotkeys now).
  "Lock", "Team Planner",
  // Deploy board hexes: Tank = front line, Carry = back line, columns 1-4 (left->right).
  "Tank 1", "Tank 2", "Tank 3", "Tank 4",
  "Carry 1", "Carry 2", "Carry 3", "Carry 4",
  // Row dial endpoints: the 5 columns between Left/Right are interpolated, not calibrated.
  "Row 1 Left", "Row 1 Right", "Row 2 Left", "Row 2 Right",
  "Row 3 Left", "Row 3 Right", "Row 4 Left", "Row 4 Right"
];

// Suggested coordinate sets (free text is also allowed via the datalist input).
const DEFAULT_SETS = ["1080p", "1440p", "4K"];

let websocket = null;
let pluginUUID = null;
let actionInfo = {};
let currentSettings = {};

function connectElgatoStreamDeckSocket(inPort, inUUID, inRegisterEvent, inInfo, inActionInfo) {
  pluginUUID = inUUID;
  try { actionInfo = JSON.parse(inActionInfo); } catch (e) { actionInfo = {}; }

  websocket = new WebSocket("ws://127.0.0.1:" + inPort);

  websocket.onopen = function () {
    websocket.send(JSON.stringify({ event: inRegisterEvent, uuid: inUUID }));

    // Load the per-key settings that came in the registration payload.
    currentSettings = (actionInfo.payload && actionInfo.payload.settings) || {};
    seedDropdowns();
    loadSettingsIntoForm();

    // Ask Stream Deck for the global coordinate store (to list existing sets) AND
    // demonstrate the PI -> plugin channel (the plugin replies with sendToPropertyInspector).
    requestGlobalSettings();
    sendToPlugin({ command: "getSets" });
  };

  websocket.onmessage = function (evt) {
    let data;
    try { data = JSON.parse(evt.data); } catch (e) { return; }

    if (data.event === "didReceiveSettings") {
      currentSettings = (data.payload && data.payload.settings) || {};
      loadSettingsIntoForm();
    } else if (data.event === "didReceiveGlobalSettings") {
      const g = (data.payload && data.payload.settings) || {};
      populateSetList(g.sets ? Object.keys(g.sets) : []);
    } else if (data.event === "sendToPropertyInspector") {
      const p = data.payload || {};
      if (p.event === "setsList") populateSetList(p.sets || []);
    }
  };
}

// ---- Outgoing messages ----

function setSettings(payload) {
  if (!websocket) return;
  websocket.send(JSON.stringify({ event: "setSettings", context: pluginUUID, payload: payload }));
}

function sendToPlugin(payload) {
  if (!websocket) return;
  websocket.send(JSON.stringify({
    event: "sendToPlugin",
    action: actionInfo.action,
    context: pluginUUID,
    payload: payload
  }));
}

function requestGlobalSettings() {
  if (!websocket) return;
  websocket.send(JSON.stringify({ event: "getGlobalSettings", context: pluginUUID }));
}

// ---- Form <-> settings ----

function fieldIds() {
  return (window.PI_CONFIG && window.PI_CONFIG.fields) || [];
}

function seedDropdowns() {
  // Slot suggestions.
  const slotList = document.getElementById("slotName-list");
  if (slotList) slotList.innerHTML = SLOTS.map(s => `<option value="${s}">`).join("");
  // Set suggestions (defaults; existing sets get merged in later).
  populateSetList([]);
}

function populateSetList(existing) {
  const list = document.getElementById("coordSet-list");
  if (!list) return;
  const merged = [];
  if (window.PI_CONFIG && window.PI_CONFIG.includeActiveOption) merged.push("(active)");
  DEFAULT_SETS.forEach(s => merged.push(s));
  (existing || []).forEach(s => { if (merged.indexOf(s) === -1) merged.push(s); });
  list.innerHTML = merged.map(s => `<option value="${s}">`).join("");
}

function loadSettingsIntoForm() {
  fieldIds().forEach(id => {
    const el = document.getElementById(id);
    if (!el) return;
    if (currentSettings[id] !== undefined && currentSettings[id] !== null) {
      el.value = currentSettings[id];
    }
  });
}

function saveForm() {
  const payload = {};
  fieldIds().forEach(id => {
    const el = document.getElementById(id);
    if (el) payload[id] = el.value;
  });
  currentSettings = payload;
  setSettings(payload);
}

// Wire change/blur handlers once the DOM is ready.
document.addEventListener("DOMContentLoaded", function () {
  fieldIds().forEach(id => {
    const el = document.getElementById(id);
    if (!el) return;
    el.addEventListener("change", saveForm);
    el.addEventListener("blur", saveForm);
  });
});
