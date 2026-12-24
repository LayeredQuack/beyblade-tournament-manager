using BeybladeTournamentServer.SocketMessage;

namespace BeybladeTournamentServer.Realtime;

/// <summary>What a handler wants sent back, and what the other connected screens should be told.</summary>
public sealed record SocketReply(string Type, object Payload, TournamentChange? Change = null, Notice? Notice = null)
{
    public static SocketReply State(TournamentSnapshot snapshot, string? changeType = null) =>
        new(
            SocketMessageTypes.TournamentState,
            new TournamentStateResponsePayload(snapshot),
            changeType is null ? null : new TournamentChange(changeType, snapshot));

    public static SocketReply Error(string code, string message) =>
        new(SocketMessageTypes.Error, new SocketErrorResponsePayload(Code: code, Message: message, Details: null));
}

/// <summary>A message for the other connected screens that is not about one tournament.</summary>
public sealed record Notice(string Type, object Payload);

public sealed record TournamentChange(string ChangeType, TournamentSnapshot Snapshot);
