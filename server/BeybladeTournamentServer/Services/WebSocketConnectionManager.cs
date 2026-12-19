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
        await connection.SendLock.WaitAsync(cancellationToken);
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
                cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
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
}
