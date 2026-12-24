using System.Text.Json;
using BeybladeTournamentServer.SocketMessage;

namespace BeybladeTournamentServer.Realtime;

/// <summary>
/// One parsed client message. Fields normally sit in the envelope's payload; a message that
/// has no payload object may carry them at the top level instead.
/// </summary>
public sealed class SocketRequest
{
    private readonly JsonElement _root;
    private readonly JsonElement _body;

    private SocketRequest(JsonElement root, SocketEnvelope<JsonElement>? envelope)
    {
        _root = root;
        _body = envelope?.Payload.ValueKind == JsonValueKind.Object ? envelope.Payload : root;
        Type = envelope?.Type;
        RequestId = envelope?.RequestId;
    }

    public string? Type { get; }

    public Guid? RequestId { get; }

    /// <exception cref="JsonException">The message is not a JSON envelope.</exception>
    public static SocketRequest Parse(string message)
    {
        using var document = JsonDocument.Parse(message);
        var envelope = document.RootElement.Deserialize<SocketEnvelope<JsonElement>>(SocketJson.Options);
        return new SocketRequest(document.RootElement.Clone(), envelope);
    }

    public TPayload Read<TPayload>() where TPayload : class =>
        _body.Deserialize<TPayload>(SocketJson.Options)
        ?? throw new JsonException("The message has no payload.");

    /// <summary>Returns 0 when the message names no tournament.</summary>
    public long ReadTournamentId()
    {
        var tournamentId = FindTournamentId(_root);
        return tournamentId > 0 ? tournamentId : FindTournamentId(_body);
    }

    private static long FindTournamentId(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object ||
            (!element.TryGetProperty("tournamentId", out var id) && !element.TryGetProperty("TournamentId", out id)))
        {
            return 0;
        }

        return id.ValueKind switch
        {
            JsonValueKind.Number when id.TryGetInt64(out var number) => number,
            JsonValueKind.String when long.TryParse(id.GetString(), out var parsed) => parsed,
            _ => 0
        };
    }
}
