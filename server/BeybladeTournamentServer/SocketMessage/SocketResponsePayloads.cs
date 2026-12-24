using System.Collections.Generic;

namespace BeybladeTournamentServer.SocketMessage;

/// <summary>
/// Payload for: players-loaded
/// </summary>
public sealed record PlayersLoadedResponsePayload(
    IReadOnlyList<PlayerListItem> Players,
    int TotalCount,
    int Limit,
    int Offset);

/// <summary>
/// Payload for: player-created and player-updated
/// </summary>
public sealed record PlayerChangedResponsePayload(
    PlayerListItem Player);

/// <summary>
/// Payload for: past-tournaments-loaded
/// </summary>
public sealed record PastTournamentsLoadedResponsePayload(
    IReadOnlyList<TournamentSummary> Tournaments,
    int TotalCount,
    int Limit,
    int Offset);

/// <summary>
/// Payload for: active-tournaments-loaded
///
/// Active tournaments include their full state because the active-tournament
/// page needs players, standings, Swiss matches, and top-cut bracket data.
/// </summary>
public sealed record ActiveTournamentsLoadedResponsePayload(
    IReadOnlyList<TournamentSnapshot> Tournaments);

/// <summary>
/// Payload for: tournament-created
///
/// Compact create acknowledgement. The client follows up with get-tournament
/// for the full snapshot.
/// </summary>
public sealed record CreatedTournamentResult(
    int TournamentId,
    string TournamentName,
    int SwissRounds,
    int TopCutSize,
    int PlayerCount,
    bool ShouldPostRestUpdates);

/// <summary>
/// Payload for: tournament-state
/// </summary>
public sealed record TournamentStateResponsePayload(
    TournamentSnapshot Tournament);

/// <summary>
/// Payload for: next-match-loaded
///
/// NextMatch is null when no playable match is currently available.
/// Status explains why it is null.
/// </summary>
public sealed record NextMatchLoadedResponsePayload(
    long TournamentId,
    string Status,
    TournamentMatch? NextMatch);

/// <summary>
/// Payload for an unsolicited server broadcast:
/// tournament-changed
///
/// Broadcast messages normally do not have a requestId because they are
/// sent to all connected clients after a tournament state change.
/// </summary>
public sealed record TournamentChangedEventPayload(
    string ChangeType,
    TournamentSnapshot Tournament);

/// <summary>
/// Payload for: error
/// </summary>
public sealed record SocketErrorResponsePayload(
    string Code,
    string Message,
    IReadOnlyDictionary<string, IReadOnlyList<string>>? Details);
/// <summary>
/// Payload for the server-version message sent immediately after a client connects.
/// JoinUrls are addresses that other devices on the network can open.
/// </summary>
public sealed record ServerVersionResponsePayload(string Version, IReadOnlyList<string> JoinUrls);

/// <summary>Payload for: rest-target-updated</summary>
public sealed record RestTargetUpdatedResponsePayload(string Ip, int Port);
