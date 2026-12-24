using System.Text.Json;
using BeybladeTournamentServer.Services;

namespace BeybladeTournamentServer.Realtime;

/// <summary>
/// Finds the handler for each client message, then sends its reply and announces its change.
/// All problems reach the client as an error reply with a stable code.
/// </summary>
public sealed class SocketMessageRouter
{
    private readonly Dictionary<string, SocketMessageHandler> _handlers;
    private readonly WebSocketConnectionManager _connections;
    private readonly TournamentBroadcaster _broadcaster;
    private readonly ILogger<SocketMessageRouter> _logger;

    // Requests are handled one at a time across all connections, including their
    // broadcast. Otherwise two operators saving together could have an older
    // snapshot delivered after a newer one, leaving screens on stale pairings.
    private readonly SemaphoreSlim _gate = new(1, 1);

    public SocketMessageRouter(
        IEnumerable<ISocketMessageModule> modules,
        WebSocketConnectionManager connections,
        TournamentBroadcaster broadcaster,
        ILogger<SocketMessageRouter> logger)
    {
        _handlers = new Dictionary<string, SocketMessageHandler>(
            modules.SelectMany(module => module.Handlers), StringComparer.OrdinalIgnoreCase);
        _connections = connections;
        _broadcaster = broadcaster;
        _logger = logger;
    }

    /// <param name="disconnected">Cancels waiting and replying, but never a request that has started.</param>
    /// <param name="stopping">Cancels the request itself, when the server shuts down.</param>
    public async Task RouteAsync(
        Guid connectionId,
        string message,
        CancellationToken disconnected,
        CancellationToken stopping)
    {
        await _gate.WaitAsync(disconnected);
        try
        {
            // Once started, a request runs to completion even if this browser disconnects,
            // so the result is saved and every other screen hears about it.
            var response = await HandleAsync(connectionId, message, stopping);
            await _connections.SendAsync(connectionId, response, disconnected);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<string> HandleAsync(Guid connectionId, string message, CancellationToken cancellationToken)
    {
        Guid? requestId = null;

        try
        {
            var request = SocketRequest.Parse(message);
            requestId = request.RequestId;

            if (request.Type is null || !_handlers.TryGetValue(request.Type, out var handler))
            {
                return SocketJson.Error(
                    "UNSUPPORTED_MESSAGE_TYPE",
                    $"Unsupported message type: {request.Type ?? "(missing)"}",
                    requestId);
            }

            var reply = await handler(request, cancellationToken);
            if (reply.Change is { } change)
            {
                await _broadcaster.AnnounceAsync(change, connectionId, cancellationToken);
            }

            return SocketJson.Message(reply.Type, reply.Payload, requestId);
        }
        catch (KeyNotFoundException ex)
        {
            _logger.LogWarning(ex, "Requested resource not found handling WebSocket message");
            return SocketJson.Error("NOT_FOUND", ex.Message, requestId);
        }
        catch (ArgumentException ex)
        {
            _logger.LogWarning(ex, "Validation error handling WebSocket message");
            return SocketJson.Error("VALIDATION_ERROR", ex.Message, requestId);
        }
        catch (InvalidOperationException ex)
        {
            _logger.LogWarning(ex, "Invalid tournament operation handling WebSocket message");
            return SocketJson.Error("INVALID_STATE", ex.Message, requestId);
        }
        catch (JsonException ex)
        {
            _logger.LogWarning(ex, "JSON parse error on WebSocket message");
            return SocketJson.Error("INVALID_JSON", "Malformed JSON message.", requestId);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error handling WebSocket message");
            return SocketJson.Error("INTERNAL_ERROR", "Failed to process tournament request.", requestId);
        }
    }
}
