using System.Net.WebSockets;
using System.Text;
using BeybladeTournamentServer.Hosting;
using BeybladeTournamentServer.Integration;
using BeybladeTournamentServer.Services;
using BeybladeTournamentServer.SocketMessage;

namespace BeybladeTournamentServer.Realtime;

/// <summary>The <c>/ws</c> connection: greets a client, then passes each complete text message to the router.</summary>
public static class SocketEndpoint
{
    private const int MaxMessageBytes = 1024 * 1024;

    public static IServiceCollection AddTournamentSocket(this IServiceCollection services) =>
        services
            .AddSingleton<WebSocketConnectionManager>()
            .AddSingleton<TournamentBroadcaster>()
            .AddSingleton<ISocketMessageModule, TournamentMessages>()
            .AddSingleton<ISocketMessageModule, PlayerMessages>()
            .AddSingleton<ISocketMessageModule, RestTargetMessages>()
            .AddSingleton<SocketMessageRouter>();

    public static void MapTournamentSocket(this WebApplication app) =>
        app.Map("/ws", (
            HttpContext context,
            WebSocketConnectionManager connections,
            SocketMessageRouter router,
            RestTargetSettingsService restTarget) =>
            AcceptAsync(context, connections, router, restTarget, app.Logger, app.Lifetime.ApplicationStopping));

    private static async Task AcceptAsync(
        HttpContext context,
        WebSocketConnectionManager connections,
        SocketMessageRouter router,
        RestTargetSettingsService restTarget,
        ILogger logger,
        CancellationToken stopping)
    {
        if (!context.WebSockets.IsWebSocketRequest)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        using var webSocket = await context.WebSockets.AcceptWebSocketAsync();
        logger.LogInformation("Angular client connected via WebSocket");

        // Stop listening when the server shuts down; otherwise it waits for every open browser.
        using var listening = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted, stopping);
        var connectionId = connections.Register(webSocket);
        try
        {
            await GreetAsync(connections, connectionId, restTarget, listening.Token);

            while (await ReceiveTextAsync(webSocket, logger, listening.Token) is { } message)
            {
                logger.LogInformation("Received from Angular: {Message}", message);
                await router.RouteAsync(connectionId, message, listening.Token, stopping);
            }
        }
        catch (OperationCanceledException) when (listening.IsCancellationRequested)
        {
            // Expected when the client disconnects or the server is stopping.
        }
        catch (WebSocketException ex)
        {
            logger.LogDebug(ex, "WebSocket connection {ConnectionId} closed unexpectedly", connectionId);
        }
        finally
        {
            await connections.UnregisterAsync(connectionId);
        }
    }

    private static async Task GreetAsync(
        WebSocketConnectionManager connections,
        Guid connectionId,
        RestTargetSettingsService restTarget,
        CancellationToken cancellationToken)
    {
        await connections.SendAsync(
            connectionId,
            SocketJson.Message(SocketMessageTypes.ServerVersion, new ServerVersionResponsePayload(ServerVersion.Read())),
            cancellationToken);

        // Publish the effective REST destination. This comes from appsettings.json
        // unless the browser has a saved per-user override to apply afterward.
        var target = restTarget.Current;
        await connections.SendAsync(
            connectionId,
            SocketJson.Message(
                SocketMessageTypes.RestTargetUpdated,
                new RestTargetUpdatedResponsePayload(target.Ip, target.Port)),
            cancellationToken);
    }

    /// <summary>
    /// Collects the frames of the next text message, skipping binary ones.
    /// Returns null once the connection has ended or sent more than it is allowed to.
    /// </summary>
    private static async Task<string?> ReceiveTextAsync(
        WebSocket webSocket,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        var buffer = new byte[1024 * 16];
        using var incoming = new MemoryStream();

        while (webSocket.State == WebSocketState.Open && !cancellationToken.IsCancellationRequested)
        {
            var result = await webSocket.ReceiveAsync(new ArraySegment<byte>(buffer), cancellationToken);

            if (result.MessageType == WebSocketMessageType.Close)
            {
                await webSocket.CloseAsync(WebSocketCloseStatus.NormalClosure, "Closing", CancellationToken.None);
                logger.LogInformation("Angular client disconnected");
                return null;
            }

            incoming.Write(buffer, 0, result.Count);
            if (incoming.Length > MaxMessageBytes)
            {
                await webSocket.CloseAsync(
                    WebSocketCloseStatus.MessageTooBig, "Message too large", CancellationToken.None);
                return null;
            }

            if (!result.EndOfMessage) continue;

            if (result.MessageType == WebSocketMessageType.Text)
            {
                return Encoding.UTF8.GetString(incoming.GetBuffer(), 0, (int)incoming.Length);
            }

            logger.LogInformation("Ignored binary message of length: {Length}", incoming.Length);
            incoming.SetLength(0);
        }

        return null;
    }
}
