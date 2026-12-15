using System;

namespace BeybladeTournamentServer.Models;

public sealed record TournamentSummary(
    long Id,
    string Name,
    string Status,
    int CurrentRound,
    int SwissRoundsTotal,
    int TopCutSize,
    bool IncludeThirdPlaceMatch,
    DateTime? CreatedAt,
    DateTime? UpdatedAt
);

public sealed record TournamentPlayer(
    long EntryId,
    long PlayerId,
    string Username,
    string DisplayName,
    string? ProfilePictureUrl,
    int Seed,
    bool IsEliminated
);

public sealed record TournamentStanding(
    int Rank,
    long EntryId,
    long PlayerId,
    string Username,
    string DisplayName,
    string? ProfilePictureUrl,
    int Seed,
    int Wins,
    int Losses,
    int Byes,
    int PointsGiven,
    int PointsReceived,
    int PointDifferential,
    bool IsEliminated
);

public sealed record TournamentMatch(
    long Id,
    long TournamentId,
    string Stage,
    int RoundNumber,
    int BracketSlot,
    long Player1EntryId,
    string Player1Name,
    long? Player2EntryId,
    string? Player2Name,
    long? WinnerEntryId,
    int Player1Points,
    int Player2Points,
    bool IsBye,
    bool IsCompleted,
    DateTime? CompletedAt
);

public sealed record TournamentSnapshot(
    TournamentSummary Summary,
    IReadOnlyList<TournamentPlayer> Players,
    IReadOnlyList<TournamentStanding> Standings,
    IReadOnlyList<TournamentMatch> Matches
);
