using System.Collections.Generic;

namespace BeybladeTournamentServer.SocketMessage;

/// <summary>
/// Player data submitted while creating a tournament.
/// The Manage Tournament UI only adds already-registered directory
/// players. The server still finds-or-creates by username so older
/// clients and swap-in substitutes keep working.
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
    IReadOnlyList<TournamentSetupPlayer> Players,
    bool IncludeThirdPlaceMatch = false,
    int StadiumCount = 1);

/// <summary>
/// Payload for: get-players
/// </summary>
public sealed record GetPlayersRequestPayload(
    string? SearchText,
    int? Limit,
    int? Offset,
    bool? IncludeRecords,
    bool? IsDisabled = false);

/// <summary>
/// Payload for: create-player
/// </summary>
public sealed record CreatePlayerRequestPayload(
    string Username,
    string DisplayName,
    string? ProfilePictureUrl,
    string? ContactInfo = null);

/// <summary>
/// Payload for: update-player
///
/// This is a full profile update rather than a patch update:
/// - DisplayName is required.
/// - ProfilePictureUrl may be null to clear the saved picture.
/// - ContactInfo may be null or empty to clear saved contact information.
/// - Username is intentionally not editable.
///
/// Full replacement avoids ambiguity between "property omitted" and
/// "property explicitly set to null" in JSON.
/// </summary>
public sealed record UpdatePlayerRequestPayload(
    long PlayerId,
    string DisplayName,
    string? ProfilePictureUrl,
    string? ContactInfo = null);

/// <summary>Payload for: set-player-disabled</summary>
public sealed record SetPlayerDisabledRequestPayload(long PlayerId, bool IsDisabled);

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
/// Payload for: update-match-beyblades
/// Updates the combo text for one participant in one specific match.
/// </summary>
public sealed record UpdateMatchBeybladesRequestPayload(
    long TournamentId,
    long MatchId,
    long EntryId,
    string Beyblades);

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

/// <summary>
/// Payload for: update-tournament
///
/// Edits an in-progress event. Swiss rounds cannot be reduced below the
/// current (already generated) round. Top-cut size and 3rd-place may be
/// changed while the event is still in Swiss. The number of stadiums can change
/// at any time; null leaves it as it is.
/// </summary>
public sealed record UpdateTournamentRequestPayload(
    long TournamentId,
    string Name,
    int SwissRoundsTotal,
    int TopCutSize,
    bool IncludeThirdPlaceMatch,
    int? StadiumCount = null);

/// <summary>
/// Payload for: drop-tournament-player
///
/// Marks a roster entry as dropped. Any incomplete match involving that
/// player is converted into a bye for the remaining opponent.
/// </summary>
public sealed record DropTournamentPlayerRequestPayload(
    long TournamentId,
    long EntryId);

/// <summary>
/// Payload for: swap-tournament-player
///
/// Substitutes a different player into an existing tournament entry.
/// Past match results stay on the same entry id.
/// </summary>
public sealed record SwapTournamentPlayerRequestPayload(
    long TournamentId,
    long EntryId,
    string Username,
    string DisplayName);
/// <summary>Payload for: set-rest-target</summary>
public sealed record SetRestTargetRequestPayload(string Ip, int Port);
