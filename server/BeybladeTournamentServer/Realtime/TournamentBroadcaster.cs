using BeybladeTournamentServer.Services;
using BeybladeTournamentServer.SocketMessage;

namespace BeybladeTournamentServer.Realtime;

/// <summary>Tells connected screens that a tournament changed.</summary>
public sealed class TournamentBroadcaster(WebSocketConnectionManager connections)
{
    /// <param name="exceptConnectionId">The screen that made the change; it receives a reply instead.</param>
    public Task AnnounceAsync(
        TournamentChange change,
        Guid? exceptConnectionId = null,
        CancellationToken cancellationToken = default) =>
        connections.BroadcastAsync(
            SocketJson.Message(
                SocketMessageTypes.TournamentChanged,
                new TournamentChangedEventPayload(change.ChangeType, change.Snapshot)),
            exceptConnectionId,
            cancellationToken);

    public Task SendAsync(Notice notice, Guid exceptConnectionId, CancellationToken cancellationToken = default) =>
        connections.BroadcastAsync(SocketJson.Message(notice.Type, notice.Payload), exceptConnectionId, cancellationToken);
}
