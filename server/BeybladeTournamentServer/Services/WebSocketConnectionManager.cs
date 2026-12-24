using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;

namespace BeybladeTournamentServer.Services;

/// <summary>
/// Tracks live WebSocket clients and serializes sends per connection. A failed
/// connection is removed without preventing delivery to the remaining clients.
/// </summary>
public sealed class WebSocketConnectionManager
{
    private sealed class Connection(WebSocket socket)
    {
        public WebSocket Socket { get; } = socket;
        public SemaphoreSlim SendLock { get; } = new(1, 1);
    }

    /// <summary>
    /// A sleeping phone keeps its socket "open" but stops reading. Without a limit, sending
    /// to it blocks forever and every operator save hangs behind it. Such clients are dropped;
    /// the browser reconnects and reloads the current state when it wakes up.
    /// </summary>
    private static readonly TimeSpan SendTimeout = TimeSpan.FromSeconds(3);

    private readonly ConcurrentDictionary<Guid, Connection> _connections = new();
    private readonly ILogger<WebSocketConnectionManager> _logger;

    public WebSocketConnectionManager(ILogger<WebSocketConnectionManager> logger)
    {
        _logger = logger;
    }

    public Guid Register(WebSocket socket)
    {
        ArgumentNullException.ThrowIfNull(socket);
        var id = Guid.NewGuid();
        _connections[id] = new Connection(socket);
        _logger.LogInformation("Registered WebSocket client {ConnectionId}; {Count} connected", id, _connections.Count);
        return id;
    }

    public async Task UnregisterAsync(Guid connectionId)
    {
        if (!_connections.TryRemove(connectionId, out var connection))
        {
            return;
        }

        await connection.SendLock.WaitAsync();
        connection.SendLock.Release();
        _logger.LogInformation("Removed WebSocket client {ConnectionId}; {Count} connected", connectionId, _connections.Count);
    }

    public async Task SendAsync(
        Guid connectionId,
        string message,
        CancellationToken cancellationToken = default)
    {
        if (!_connections.TryGetValue(connectionId, out var connection))
        {
            return;
        }

        await SendToConnectionAsync(connectionId, connection, message, cancellationToken);
    }

    public async Task BroadcastAsync(
        string message,
        Guid? excludeConnectionId = null,
        CancellationToken cancellationToken = default)
    {
        var sends = _connections
            .Where(pair => pair.Key != excludeConnectionId)
            .Select(pair => SendToConnectionAsync(pair.Key, pair.Value, message, cancellationToken));

        await Task.WhenAll(sends);
    }

    private async Task SendToConnectionAsync(
        Guid connectionId,
        Connection connection,
        string message,
        CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(SendTimeout);

        try
        {
            await connection.SendLock.WaitAsync(timeout.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            DropUnresponsive(connectionId, connection);
            return;
        }

        try
        {
            if (connection.Socket.State != WebSocketState.Open)
            {
                _connections.TryRemove(connectionId, out _);
                return;
            }

            var bytes = Encoding.UTF8.GetBytes(message);
            await connection.Socket.SendAsync(
                new ArraySegment<byte>(bytes),
                WebSocketMessageType.Text,
                endOfMessage: true,
                timeout.Token);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            DropUnresponsive(connectionId, connection);
        }
        catch (Exception ex) when (ex is WebSocketException or ObjectDisposedException or InvalidOperationException)
        {
            _logger.LogDebug(ex, "Removing WebSocket client {ConnectionId} after send failure", connectionId);
            _connections.TryRemove(connectionId, out _);
        }
        finally
        {
            connection.SendLock.Release();
        }
    }

    private void DropUnresponsive(Guid connectionId, Connection connection)
    {
        _logger.LogWarning("Dropping WebSocket client {ConnectionId}: it stopped receiving updates.", connectionId);
        _connections.TryRemove(connectionId, out _);
        connection.Socket.Abort();
    }
}
