using System;
using System.Collections.Generic;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using BarRaider.SdTools;
using Newtonsoft.Json.Linq;

namespace TftDeck.Bridge
{
    /// <summary>
    /// The LOCAL bridge — a tiny WebSocket SERVER on 127.0.0.1 that the Overwolf
    /// app connects to and pushes normalized TFT snapshots into.
    ///
    /// WHY THE SERVER LIVES HERE (not in the Overwolf app):
    ///   Overwolf cannot host a WebSocket server (overwolf.web.server is HTTP-only;
    ///   its WebSocket API is client-only). So the plugin hosts the server and the
    ///   Overwolf app is the client. The data flow is unchanged:
    ///       TFT -> GEP -> Overwolf app -> [WS push] -> THIS server -> keys.
    ///
    /// Loopback only (127.0.0.1). Binding to a 127.0.0.1 prefix does not require an
    /// admin urlacl on Windows. Any snapshot a producer pushes is rebroadcast to all
    /// other connected clients, so the bridge-test observer can see live state too.
    ///
    /// Singleton: started once from Program.Main; actions read LatestState and
    /// subscribe to Updated.
    /// </summary>
    public sealed class BridgeServer
    {
        public const int DefaultPort = 49321;

        private static readonly Lazy<BridgeServer> _instance =
            new Lazy<BridgeServer>(() => new BridgeServer(DefaultPort));
        public static BridgeServer Instance => _instance.Value;

        private readonly int _port;
        private readonly object _lock = new object();
        private readonly List<WebSocket> _clients = new List<WebSocket>();
        private HttpListener _listener;
        private CancellationTokenSource _cts;

        /// <summary>The most recent snapshot received (LiveState.Empty until one arrives).</summary>
        public LiveState LatestState { get; private set; } = LiveState.Empty;

        /// <summary>Raised on every received snapshot AND on connect/disconnect changes.</summary>
        public event Action StateChanged;

        private BridgeServer(int port) { _port = port; }

        /// <summary>True when a producer (the Overwolf app) is connected and pushing.</summary>
        public bool HasProducer
        {
            get { lock (_lock) { return _clients.Count > 0; } }
        }

        /// <summary>
        /// True when we have a recent snapshot. Actions use this for the "no data"
        /// state: if the bridge disconnects or no game is feeding it, this goes false.
        /// </summary>
        public bool HasFreshData(TimeSpan within)
        {
            return LatestState != null
                && LatestState.ReceivedUtc != DateTime.MinValue
                && (DateTime.UtcNow - LatestState.ReceivedUtc) <= within;
        }

        public void Start()
        {
            lock (_lock)
            {
                if (_listener != null) return;
                _cts = new CancellationTokenSource();
                _listener = new HttpListener();
                // Root prefix on loopback — accept WS upgrades on any path (the app
                // uses /tft). Trailing slash is required by HttpListener.
                _listener.Prefixes.Add($"http://127.0.0.1:{_port}/");
            }

            try
            {
                _listener.Start();
                Logger.Instance.LogMessage(TracingLevel.INFO,
                    $"[Bridge] WebSocket server listening on ws://127.0.0.1:{_port}/tft");
                _ = AcceptLoopAsync(_cts.Token);
            }
            catch (Exception ex)
            {
                Logger.Instance.LogMessage(TracingLevel.ERROR,
                    $"[Bridge] failed to start on port {_port}: {ex.Message}");
            }
        }

        private async Task AcceptLoopAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested && _listener != null && _listener.IsListening)
            {
                HttpListenerContext ctx;
                try
                {
                    ctx = await _listener.GetContextAsync();
                }
                catch (Exception)
                {
                    break; // listener stopped/disposed
                }

                if (ctx.Request.IsWebSocketRequest)
                {
                    _ = HandleClientAsync(ctx, ct);
                }
                else
                {
                    // Friendly response for a browser hitting the port directly.
                    try
                    {
                        var body = Encoding.UTF8.GetBytes("TFTDeck bridge — connect a WebSocket to /tft");
                        ctx.Response.StatusCode = 200;
                        ctx.Response.ContentType = "text/plain";
                        await ctx.Response.OutputStream.WriteAsync(body, 0, body.Length, ct);
                        ctx.Response.Close();
                    }
                    catch { /* ignore */ }
                }
            }
        }

        private async Task HandleClientAsync(HttpListenerContext ctx, CancellationToken ct)
        {
            WebSocket socket;
            try
            {
                var wsCtx = await ctx.AcceptWebSocketAsync(subProtocol: null);
                socket = wsCtx.WebSocket;
            }
            catch (Exception ex)
            {
                Logger.Instance.LogMessage(TracingLevel.WARN, $"[Bridge] WS handshake failed: {ex.Message}");
                return;
            }

            lock (_lock) { _clients.Add(socket); }
            Logger.Instance.LogMessage(TracingLevel.INFO, "[Bridge] client connected");
            RaiseStateChanged();

            var buffer = new byte[16 * 1024];
            var sb = new StringBuilder();
            try
            {
                while (socket.State == WebSocketState.Open && !ct.IsCancellationRequested)
                {
                    WebSocketReceiveResult result;
                    sb.Clear();
                    do
                    {
                        result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), ct);
                        if (result.MessageType == WebSocketMessageType.Close)
                        {
                            await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", ct);
                            break;
                        }
                        sb.Append(Encoding.UTF8.GetString(buffer, 0, result.Count));
                    }
                    while (!result.EndOfMessage);

                    if (result.MessageType == WebSocketMessageType.Close) break;

                    var text = sb.ToString();
                    if (!string.IsNullOrWhiteSpace(text))
                    {
                        HandleMessage(text, socket);
                    }
                }
            }
            catch (Exception)
            {
                // Client dropped; fall through to cleanup.
            }
            finally
            {
                lock (_lock) { _clients.Remove(socket); }
                try { socket.Dispose(); } catch { }
                Logger.Instance.LogMessage(TracingLevel.INFO, "[Bridge] client disconnected");
                RaiseStateChanged();
            }
        }

        private void HandleMessage(string text, WebSocket from)
        {
            JObject o;
            try { o = JObject.Parse(text); }
            catch { return; } // ignore non-JSON

            // Hello/handshake frames from producers/observers — ignore but don't treat
            // as a snapshot.
            if (o["hello"] != null) return;

            // A real snapshot has a "shop" array (the contract's required field).
            if (o["shop"] == null && o["gold"] == null && o["bench"] == null) return;

            LatestState = LiveState.FromJson(o);
            RaiseStateChanged();

            // Rebroadcast verbatim to all OTHER clients (e.g. the bridge-test observer).
            Rebroadcast(text, from);
        }

        private void Rebroadcast(string text, WebSocket except)
        {
            List<WebSocket> targets;
            lock (_lock) { targets = new List<WebSocket>(_clients); }
            var bytes = Encoding.UTF8.GetBytes(text);
            foreach (var ws in targets)
            {
                if (ReferenceEquals(ws, except)) continue;
                if (ws.State != WebSocketState.Open) continue;
                try
                {
                    _ = ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, CancellationToken.None);
                }
                catch { /* best effort */ }
            }
        }

        private void RaiseStateChanged()
        {
            try { StateChanged?.Invoke(); }
            catch (Exception ex)
            {
                Logger.Instance.LogMessage(TracingLevel.WARN, $"[Bridge] StateChanged handler threw: {ex.Message}");
            }
        }

        public void Stop()
        {
            try { _cts?.Cancel(); } catch { }
            lock (_lock)
            {
                foreach (var ws in _clients)
                {
                    try { ws.Abort(); } catch { }
                }
                _clients.Clear();
            }
            try { _listener?.Stop(); _listener?.Close(); } catch { }
            _listener = null;
        }
    }
}
