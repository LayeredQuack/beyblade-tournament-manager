using System.Text.Json;
using BeybladeTournamentServer.SocketMessage;

namespace BeybladeTournamentServer.Realtime;

/// <summary>The one place that turns messages into WebSocket JSON and back.</summary>
public static class SocketJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    public static string Message(string type, object payload, Guid? requestId = null) =>
        JsonSerializer.Serialize(new SocketEnvelope<object>(type, requestId, payload), Options);

    public static string Error(string code, string message, Guid? requestId = null) =>
        Message(
            SocketMessageTypes.Error,
            new SocketErrorResponsePayload(Code: code, Message: message, Details: null),
            requestId);
}
