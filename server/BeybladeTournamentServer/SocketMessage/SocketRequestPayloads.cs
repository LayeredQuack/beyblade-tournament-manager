using System.Collections.Generic;

namespace BeybladeTournamentServer.SocketMessage;

/// <summary>
/// Player data submitted while creating a tournament.
/// This supports the current behavior where the server can find or create
/// a player by username during tournament setup.
/// </summary>
public sealed record TournamentSetupPlayer(
    string Username,
    string DisplayName);

/// <summary>
/// Payload for: start-tournament
/// </summary>
public sealed record StartTournamentRequestPayload(
    string Name,
    int SwissRoundsTotal,
    int TopCutSize,
    IReadOnlyList<TournamentSetupPlayer> Players);

/// <summary>
/// Payload for: get-players
/// </summary>
public sealed record GetPlayersRequestPayload(
    string? SearchText,
    int? Limit,
    int? Offset,
    bool? IncludeRecords);

/// <summary>
/// Payload for: create-player
/// </summary>
public sealed record CreatePlayerRequestPayload(
    string Username,
    string DisplayName,
    string? ProfilePictureUrl);

/// <summary>
/// Payload for: update-player
///
/// This is a full profile update rather than a patch update:
/// - DisplayName is required.
/// - ProfilePictureUrl may be null to clear the saved picture.
/// - Username is intentionally not editable.
///
/// Full replacement avoids ambiguity between "property omitted" and
/// "property explicitly set to null" in JSON.
/// </summary>
public sealed record UpdatePlayerRequestPayload(
    long PlayerId,
    string DisplayName,
    string? ProfilePictureUrl);

/// <summary>
/// Payload for: get-past-tournaments
/// </summary>
public sealed record GetPastTournamentsRequestPayload(
    int? Limit,
    int? Offset);

/// <summary>
/// Payload for: get-active-tournaments
/// </summary>
public sealed record GetActiveTournamentsRequestPayload(
    bool? IncludeCompletedMatches);

/// <summary>
/// Payload for: get-tournament
/// </summary>
public sealed record GetTournamentRequestPayload(
    long TournamentId,
    bool? IncludeMatches,
    bool? IncludeStandings);

/// <summary>
/// Payload for: record-match-result
///
/// The server determines the winner from the two submitted point values
/// and records 3/2/1 point finish counts for standings and tie-breaking.
/// </summary>
public sealed record RecordMatchResultRequestPayload(
    long TournamentId,
    long MatchId,
    int Player1Points,
    int Player2Points,
    int Player1ThreePointFinishes = 0,
    int Player1TwoPointFinishes = 0,
    int Player1OnePointFinishes = 0,
    int Player2ThreePointFinishes = 0,
    int Player2TwoPointFinishes = 0,
    int Player2OnePointFinishes = 0);

/// <summary>
/// Payload for: get-next-match
/// </summary>
public sealed record GetNextMatchRequestPayload(
    long TournamentId);

/// <summary>
/// Payload for: generate-next-round
/// </summary>
public sealed record GenerateNextRoundRequestPayload(
    long TournamentId);