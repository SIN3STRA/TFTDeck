using System;
using System.Threading;
using System.Threading.Tasks;
using BarRaider.SdTools;
using Newtonsoft.Json.Linq;
using TftDeck;            // GlobalStore, Native (same assembly, internal)
using TftDeck.Bridge;

namespace TftDeck.Actions
{
    /// <summary>
    /// Shared plumbing for the three LIVE actions. It subscribes to the bridge,
    /// re-renders when state changes, and flips to a subtle "no data" image when the
    /// bridge has no fresh snapshot (disconnected or no game feeding).
    ///
    /// The shop/bench live actions can ALSO act as buy buttons: on press they move
    /// the cursor to a calibrated slot and click, reusing the very same coordinate
    /// store the standalone Calibrate/Click actions use (slot names "Shop 1".."Shop
    /// 5" / "Bench 1".."Bench 9"). So one key both MIRRORS the live champion and BUYS
    /// it. The Live Stat action never buys. Calibrate/Click remain fully functional.
    ///
    /// COMPLIANCE: still a mirror, not an advisor. The art only shows what IS there;
    /// the click only goes to a position the USER calibrated. No ranking, no
    /// highlighting, no auto-buy — one human key press = one move + one click.
    /// </summary>
    public abstract class LiveActionBase : KeypadBase
    {
        protected static readonly TimeSpan Freshness = TimeSpan.FromSeconds(6);

        private string _lastToken = null;
        private int _rendering = 0; // 0 = idle, 1 = busy (skip overlapping renders)

        // ---- buy-on-press config (shop/bench only; ignored by Live Stat) ----
        protected bool BuyOnPress = true;       // press buys the calibrated slot
        protected string CoordSet = "(active)"; // "(active)" => follow Set Selector
        protected int ClickDelayMs = 30;        // delay between cursor move and click

        protected LiveActionBase(ISDConnection connection, InitialPayload payload)
            : base(connection, payload)
        {
            BridgeServer.Instance.StateChanged += OnStateChanged;
            // Pull the shared coordinate store so buy-on-press can resolve a slot.
            Connection.GetGlobalSettingsAsync();
        }

        /// <summary>Read the calibrate/click settings shared with the buy action.</summary>
        protected void LoadCommonSettings(JObject s)
        {
            if (s == null) return;
            if (s["buyOnPress"] != null)
            {
                var v = s["buyOnPress"].ToString().ToLowerInvariant();
                BuyOnPress = !(v == "false" || v == "0" || v == "off" || v == "no");
            }
            if (s["coordSet"] != null) CoordSet = (string)s["coordSet"];
            if (s["clickDelayMs"] != null &&
                int.TryParse((string)s["clickDelayMs"], out int ms) && ms >= 0)
            {
                ClickDelayMs = ms;
            }
        }

        /// <summary>The coordinate set this key effectively uses right now.</summary>
        protected string EffectiveSet()
        {
            // Trimmed so a stray space in the free-text PI field can't masquerade as an
            // explicit set name instead of the "(active)" sentinel.
            var c = CoordSet?.Trim();
            return (string.IsNullOrEmpty(c) || c == "(active)")
                ? GlobalStore.ActiveSet
                : c;
        }

        /// <summary>
        /// Buy: move the cursor to the calibrated slot and left-click once. If the
        /// slot isn't calibrated, alert and do nothing (scope guard — never guesses
        /// a position). Exactly one move + one click; no loops, no automation.
        /// </summary>
        protected async void BuyCalibratedSlot(string slotName)
        {
            if (!BuyOnPress) return;
            var coord = GlobalStore.GetCoord(EffectiveSet(), slotName);
            if (!coord.HasValue)
            {
                await Connection.ShowAlert();
                return;
            }
            Native.MoveCursor(coord.Value.x, coord.Value.y);
            if (ClickDelayMs > 0) await Task.Delay(ClickDelayMs);
            Native.LeftClick();
            // No ShowOk(): the press acts silently. The ShowAlert above stays only as a
            // genuine "this slot isn't calibrated" failure signal.
        }

        protected LiveState State => BridgeServer.Instance.LatestState;
        protected bool HasData => BridgeServer.Instance.HasFreshData(Freshness);

        private void OnStateChanged() => _ = SafeRenderAsync();

        // Stream Deck calls OnTick ~1Hz; we use it to notice when data goes stale
        // (producer stopped sending without disconnecting) and flip to "no data".
        public override void OnTick() => _ = SafeRenderAsync();

        private async Task SafeRenderAsync()
        {
            // Skip if a render is already in flight (token guard handles dedupe).
            if (Interlocked.CompareExchange(ref _rendering, 1, 0) != 0) return;
            try
            {
                var token = ComputeToken();
                if (token == _lastToken) return;
                _lastToken = token;
                await RenderAsync();
            }
            catch (Exception ex)
            {
                Logger.Instance.LogMessage(TracingLevel.WARN,
                    $"[Live] render failed: {ex.Message}");
            }
            finally
            {
                Interlocked.Exchange(ref _rendering, 0);
            }
        }

        /// <summary>Force a re-render on the next tick (e.g. after settings change).</summary>
        protected void Invalidate() => _lastToken = null;

        /// <summary>Invalidate and re-render immediately (e.g. deploy selection changed).</summary>
        protected void RequestRender() { _lastToken = null; _ = SafeRenderAsync(); }

        /// <summary>A cheap string that changes whenever the rendered output should.</summary>
        protected abstract string ComputeToken();

        /// <summary>Paint the key from current state.</summary>
        protected abstract Task RenderAsync();

        // ---- Pulse animation (for the tier-up glow) -------------------------------
        // A lightweight ~8fps timer that re-renders a single animated frame, bypassing
        // the token-dedup guard. Subclasses turn it on/off via SetAnimating and paint
        // each frame in RenderPulseFrameAsync. Only champions with a tier-up available
        // animate, so at most a couple keys are ever pulsing.
        private System.Threading.Timer _pulseTimer;
        private double _phase;
        private readonly object _animLock = new object();

        protected void SetAnimating(bool on)
        {
            lock (_animLock)
            {
                if (on)
                {
                    if (_pulseTimer == null)
                    {
                        _phase = 0;
                        _pulseTimer = new System.Threading.Timer(_ => OnPulseTick(), null, 0, 90);
                    }
                }
                else if (_pulseTimer != null)
                {
                    _pulseTimer.Dispose();
                    _pulseTimer = null;
                }
            }
        }

        private async void OnPulseTick()
        {
            double phase;
            lock (_animLock)
            {
                if (_pulseTimer == null) return;
                _phase += 0.16;                  // ~0.6s per breath at 90ms ticks
                if (_phase >= 1.0) _phase -= 1.0;
                phase = _phase;
            }
            try { await RenderPulseFrameAsync(phase); }
            catch { /* a dropped frame is harmless */ }
        }

        /// <summary>Paint one animated frame at the given 0..1 phase. Default: nothing.</summary>
        protected virtual Task RenderPulseFrameAsync(double phase) => Task.CompletedTask;

        // Display-only: a press just forces a refresh; it never automates anything.
        public override void KeyPressed(KeyPayload payload) { }
        public override void KeyReleased(KeyPayload payload) { Invalidate(); _ = SafeRenderAsync(); }

        public override void ReceivedGlobalSettings(ReceivedGlobalSettingsPayload payload)
        {
            // Keep the shared coordinate store current so buy-on-press resolves the
            // latest calibrated positions / active set. If this just recovered calibration
            // from the on-disk backup (a plugin reinstall wiped Stream Deck's own copy),
            // push it back so the recovery actually persists.
            if (GlobalStore.Apply(payload?.Settings))
                _ = Connection.SetGlobalSettingsAsync(GlobalStore.CloneRaw(), true);
        }

        public override void Dispose()
        {
            SetAnimating(false);
            BridgeServer.Instance.StateChanged -= OnStateChanged;
        }
    }
}
