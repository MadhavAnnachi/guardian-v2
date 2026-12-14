using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Guardian.Core;

namespace Guardian.XR
{
    /// <summary>
    /// WebSocket JSON client. The background loop never calls Unity APIs.
    /// Send and SendStop are called from the Unity main thread only, so a stop's
    /// drain-then-enqueue cannot interleave with another enqueue.
    /// Commands queued for a socket that then drops are not replayed: the bridge
    /// already disarms when the operator connection closes.
    /// </summary>
    public sealed class BridgeClient : IDisposable
    {
        private const int MaxMessageBytes = 64 * 1024;

        private struct Outbound
        {
            public int Gen;
            public string Json;
        }

        private readonly ConcurrentQueue<Outbound> outgoing = new ConcurrentQueue<Outbound>();
        private readonly ConcurrentQueue<BridgeReply> replies = new ConcurrentQueue<BridgeReply>();
        private readonly object snapshotLock = new object();
        private readonly SemaphoreSlim sendLock = new SemaphoreSlim(1, 1);
        private readonly Stopwatch clock = Stopwatch.StartNew();

        private CancellationTokenSource cts;
        private Task loop;
        private volatile ClientWebSocket socket;
        private Telemetry latest;
        private double latestAt;
        private volatile bool connected;
        private volatile string lastError;
        private int sendGen;
        private string url = "";

        public bool Connected { get { return connected; } }
        public string Url { get { return url; } }
        public string LastError { get { return lastError; } }

        public void Start(string targetUrl)
        {
            if (!StopLoop())
            {
                lastError = "previous bridge loop did not stop";
                return;
            }
            url = targetUrl ?? "";
            ClearSnapshot();
            cts = new CancellationTokenSource();
            loop = Task.Run(() => RunAsync(url, cts.Token));
        }

        /// <summary>Enqueue one text frame. Drops the message and returns false when the socket is down.</summary>
        public bool Send(string json)
        {
            // Read the generation before the connected flag: a command that races a reconnect
            // then carries the old generation and is dropped instead of reaching the new socket.
            int gen = Volatile.Read(ref sendGen);
            if (!connected || string.IsNullOrEmpty(json)) return false;
            outgoing.Enqueue(new Outbound { Gen = gen, Json = json });
            return true;
        }

        /// <summary>
        /// Stop/disarm path: drop queued messages (pending motion or commands), then enqueue
        /// these in order so they are the next frames written.
        /// </summary>
        public bool SendStop(string[] messages)
        {
            int gen = Volatile.Read(ref sendGen);
            if (!connected || messages == null) return false;
            Outbound dropped;
            while (outgoing.TryDequeue(out dropped)) { }
            for (int i = 0; i < messages.Length; i++)
            {
                if (!string.IsNullOrEmpty(messages[i]))
                    outgoing.Enqueue(new Outbound { Gen = gen, Json = messages[i] });
            }
            return true;
        }

        public bool TryGetLatest(out Telemetry t, out double ageSeconds)
        {
            lock (snapshotLock)
            {
                t = latest;
                if (t == null)
                {
                    ageSeconds = 0;
                    return false;
                }
                ageSeconds = clock.Elapsed.TotalSeconds - latestAt;
                if (ageSeconds < 0) ageSeconds = 0;
                return true;
            }
        }

        public bool TryDequeueReply(out BridgeReply reply)
        {
            return replies.TryDequeue(out reply);
        }

        /// <summary>Quit path: write queued frames on the calling thread, then give up.</summary>
        public void FlushBestEffort(TimeSpan timeout)
        {
            DateTime deadline = DateTime.UtcNow + timeout;
            ClientWebSocket ws = socket;
            if (ws == null || ws.State != WebSocketState.Open) return;
            while (DateTime.UtcNow < deadline)
            {
                TimeSpan remaining = deadline - DateTime.UtcNow;
                if (remaining <= TimeSpan.Zero) return;
                if (!sendLock.Wait(remaining)) return;
                try
                {
                    Outbound item;
                    if (!outgoing.TryDequeue(out item)) return;
                    if (item.Gen != Volatile.Read(ref sendGen) || string.IsNullOrEmpty(item.Json)) continue;
                    if (ws.State != WebSocketState.Open) return;
                    byte[] bytes = Encoding.UTF8.GetBytes(item.Json);
                    Task send = ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, CancellationToken.None);
                    if (!send.Wait(remaining))
                    {
                        try { ws.Abort(); } catch (Exception) { }
                        return;
                    }
                }
                catch (Exception ex)
                {
                    lastError = ex.GetBaseException().Message;
                    return;
                }
                finally
                {
                    sendLock.Release();
                }
            }
        }

        public void Dispose()
        {
            StopLoop();
        }

        private bool StopLoop()
        {
            CancellationTokenSource cancel = cts;
            if (cancel != null)
            {
                try { cancel.Cancel(); } catch (Exception) { }
            }
            ClientWebSocket ws = socket;
            if (ws != null)
            {
                try { ws.Abort(); } catch (Exception) { }
            }
            Task task = loop;
            if (task != null)
            {
                bool stopped;
                try { stopped = task.IsCompleted || task.Wait(TimeSpan.FromSeconds(2)); }
                catch (Exception) { stopped = true; }
                // Keep the handle if it is still running so a later Start cannot open a second socket.
                if (!stopped) return false;
                loop = null;
            }
            cts = null;
            if (cancel != null)
            {
                try { cancel.Dispose(); } catch (Exception) { }
            }
            connected = false;
            return true;
        }

        private async Task RunAsync(string targetUrl, CancellationToken ct)
        {
            double backoff = 0.5;
            while (!ct.IsCancellationRequested)
            {
                ClientWebSocket ws = null;
                bool opened = false;
                try
                {
                    ws = new ClientWebSocket();
                    ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(5);
                    using (var link = CancellationTokenSource.CreateLinkedTokenSource(ct))
                    {
                        link.CancelAfter(TimeSpan.FromSeconds(5));
                        await ws.ConnectAsync(new Uri(targetUrl), link.Token).ConfigureAwait(false);
                    }
                    int gen = Interlocked.Increment(ref sendGen);
                    socket = ws;
                    connected = true;
                    opened = true;
                    backoff = 0.5;
                    lastError = "";
                    await SessionAsync(ws, gen, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    if (ct.IsCancellationRequested) break;
                    lastError = "connect timed out";
                }
                catch (Exception ex)
                {
                    if (ct.IsCancellationRequested) break;
                    lastError = ex.GetBaseException().Message;
                }
                finally
                {
                    connected = false;
                    if (ReferenceEquals(socket, ws)) socket = null;
                    // Drop anything still addressed at the socket that just died.
                    if (opened) Interlocked.Increment(ref sendGen);
                    ClearSnapshot();
                    if (ws != null)
                    {
                        try { ws.Dispose(); } catch (Exception) { }
                    }
                }
                if (ct.IsCancellationRequested) break;
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(backoff), ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                if (!opened) backoff = Math.Min(3.0, backoff * 2.0);
            }
        }

        private async Task SessionAsync(ClientWebSocket ws, int gen, CancellationToken ct)
        {
            Task recv = ReceiveLoop(ws, ct);
            Task send = SendLoop(ws, gen, ct);
            Task finished = await Task.WhenAny(recv, send).ConfigureAwait(false);
            try { ws.Abort(); } catch (Exception) { }
            try { await Task.WhenAll(recv, send).ConfigureAwait(false); }
            catch (Exception) { }
            await finished.ConfigureAwait(false);
        }

        private async Task SendLoop(ClientWebSocket ws, int gen, CancellationToken ct)
        {
            while (!ct.IsCancellationRequested && ws.State == WebSocketState.Open)
            {
                if (outgoing.IsEmpty)
                {
                    await Task.Delay(5, ct).ConfigureAwait(false);
                    continue;
                }
                await sendLock.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    Outbound item;
                    if (!outgoing.TryDequeue(out item)) continue;
                    if (item.Gen != gen || string.IsNullOrEmpty(item.Json)) continue;
                    if (ws.State != WebSocketState.Open) return;
                    byte[] bytes = Encoding.UTF8.GetBytes(item.Json);
                    await ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, ct).ConfigureAwait(false);
                }
                finally
                {
                    sendLock.Release();
                }
            }
        }

        private async Task ReceiveLoop(ClientWebSocket ws, CancellationToken ct)
        {
            byte[] buffer = new byte[4096];
            byte[] message = new byte[MaxMessageBytes];
            int filled = 0;
            bool overflow = false;
            using var receiveTimeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            while (!ct.IsCancellationRequested && ws.State == WebSocketState.Open)
            {
                WebSocketReceiveResult result;
                receiveTimeout.CancelAfter(TimeSpan.FromSeconds(4));
                try
                {
                    result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), receiveTimeout.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    throw new TimeoutException("no data received from the bridge for 4 seconds");
                }
                finally
                {
                    receiveTimeout.CancelAfter(Timeout.Infinite);
                }
                if (result.MessageType == WebSocketMessageType.Close) return;
                if (result.MessageType != WebSocketMessageType.Text)
                {
                    overflow = true;
                }
                else if (!overflow)
                {
                    if (filled + result.Count > MaxMessageBytes) overflow = true;
                    else
                    {
                        Buffer.BlockCopy(buffer, 0, message, filled, result.Count);
                        filled += result.Count;
                    }
                }
                if (!result.EndOfMessage) continue;
                if (!overflow && filled > 0 && result.MessageType == WebSocketMessageType.Text)
                {
                    string text = Encoding.UTF8.GetString(message, 0, filled);
                    try { Accept(text); }
                    catch (Exception ex) { lastError = ex.GetBaseException().Message; }
                }
                filled = 0;
                overflow = false;
            }
        }

        private void Accept(string json)
        {
            Telemetry telemetry;
            BridgeReply reply;
            string kind = BridgeProtocol.Classify(json, out telemetry, out reply);
            if (kind == "telemetry" && telemetry != null)
            {
                lock (snapshotLock)
                {
                    latest = telemetry;
                    latestAt = clock.Elapsed.TotalSeconds;
                }
                return;
            }
            if ((kind == "ack" || kind == "error") && reply != null)
                replies.Enqueue(reply);
        }

        private void ClearSnapshot()
        {
            lock (snapshotLock)
            {
                latest = null;
                latestAt = 0;
            }
        }
    }
}
