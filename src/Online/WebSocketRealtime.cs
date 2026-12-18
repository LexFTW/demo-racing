using System;
using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace DemoRacing.Online;

/// <summary>
/// League events from the online server (<c>/ws/leagues/{id}</c>). Messages arrive on a background task
/// and are handed to the game in <see cref="Poll"/>, on the main thread. A dropped connection is retried
/// every few seconds while the league is open.
/// </summary>
public sealed class WebSocketRealtime : ILeagueRealtime
{
    private readonly string _baseUrl;
    private readonly Func<string?> _accessToken;
    private readonly ConcurrentQueue<RealtimeMessage> _inbox = new();
    private CancellationTokenSource? _cts;

    /// <param name="apiUrl">The server's http(s) address; the socket uses ws(s) on the same host.</param>
    public WebSocketRealtime(string apiUrl, Func<string?> accessToken)
    {
        _baseUrl = apiUrl.TrimEnd('/').Replace("https://", "wss://").Replace("http://", "ws://");
        _accessToken = accessToken;
    }

    public event Action<RealtimeMessage>? MessageReceived;

    public void Connect(string leagueId)
    {
        Disconnect();
        _cts = new CancellationTokenSource();
        _ = Run(leagueId, _cts.Token);
    }

    public void Disconnect()
    {
        _cts?.Cancel();
        _cts = null;
    }

    public void Poll()
    {
        while (_inbox.TryDequeue(out var msg)) MessageReceived?.Invoke(msg);
    }

    private async Task Run(string leagueId, CancellationToken ct)
    {
        var buffer = new byte[16 * 1024];
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var socket = new ClientWebSocket();
                socket.Options.SetRequestHeader(GameVersion.Header, GameVersion.Protocol.ToString());
                string token = await Task.Run(_accessToken, ct).ConfigureAwait(false) ?? "";
                var uri = new Uri($"{_baseUrl}/ws/leagues/{Uri.EscapeDataString(leagueId)}?access_token={Uri.EscapeDataString(token)}");
                await socket.ConnectAsync(uri, ct).ConfigureAwait(false);
                var text = new StringBuilder();
                while (socket.State == WebSocketState.Open && !ct.IsCancellationRequested)
                {
                    var r = await socket.ReceiveAsync(buffer, ct).ConfigureAwait(false);
                    if (r.MessageType == WebSocketMessageType.Close) break;
                    text.Append(Encoding.UTF8.GetString(buffer, 0, r.Count));
                    if (!r.EndOfMessage) continue;
                    try
                    {
                        if (JsonSerializer.Deserialize<RealtimeMessage>(text.ToString(), Json.Options) is { } msg) _inbox.Enqueue(msg);
                    }
                    catch (JsonException) { }
                    text.Clear();
                }
            }
            catch (OperationCanceledException) { return; }
            catch (Exception e) when (e is WebSocketException or UriFormatException or InvalidOperationException) { }
            try { await Task.Delay(TimeSpan.FromSeconds(5), ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
        }
    }
}
