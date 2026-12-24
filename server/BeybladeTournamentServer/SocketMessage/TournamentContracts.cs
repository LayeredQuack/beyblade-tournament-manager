using System;
using System.Collections.Generic;

namespace BeybladeTournamentServer.SocketMessage;

/// <summary>
/// Basic tournament information used in history and tournament lists.
/// </summary>
public sealed record TournamentSummary(
    long Id,
    string Name,
    string Status,
    int SwissRoundsTotal,
    int CurrentRound,
    int TopCutSize,
    int PlayerCount,
    DateTimeOffset CreatedAt,
    DateTimeOffset? CompletedAt,
    bool IncludeThirdPlaceMatch = false,
    string? ChampionName = null,
    bool ShouldPostRestUpdates = false,
    int StadiumCount = 1);

/// <summary>
/// A player registered in one specific tournament.
///
/// EntryId corresponds to tournament_entries.id.
/// PlayerId corresponds to players.id.
///
/// This replaces the earlier TournamentEntrant name.
/// </summary>
public sealed record TournamentPlayer(
    long EntryId,
    long PlayerId,
    string Username,
    string DisplayName,
    string? ProfilePictureUrl,
    int Seed,
    bool IsEliminated,
    bool IsDropped = false,
    string? ExternalUsername = null,
    string? Platform = null,
    string? Combo = null);

/// <summary>
/// Server-calculated tournament standings for one player.
/// </summary>
public sealed record TournamentStanding(
    int Rank,
    TournamentPlayer Player,
    int Wins,
    int Losses,
    int Byes,
    int PointsGiven,
    int PointsReceived,
    int PointDifferential,
    int ThreePointFinishes = 0,
    int TwoPointFinishes = 0,
    int OnePointFinishes = 0);

/// <summary>
/// One Swiss or top-cut match.
///
/// Player2 is null for a bye.
/// WinnerEntryId is null until a normal match is completed.
/// Stadium is where it is (or was) played; QueuePosition counts from 1 while it waits for one.
/// </summary>
public sealed record TournamentMatch(
    long Id,
    long TournamentId,
    string Stage,
    int RoundNumber,
    int BracketSlot,
    TournamentPlayer Player1,
    TournamentPlayer? Player2,
    long? WinnerEntryId,
    int? Player1Points,
    int? Player2Points,
    bool IsBye,
    bool IsCompleted,
    DateTimeOffset? CompletedAt,
    int Player1ThreePointFinishes = 0,
    int Player1TwoPointFinishes = 0,
    int Player1OnePointFinishes = 0,
    int Player2ThreePointFinishes = 0,
    int Player2TwoPointFinishes = 0,
    int Player2OnePointFinishes = 0,
    string Player1Beyblades = "",
    string Player2Beyblades = "",
    int? Stadium = null,
    int? QueuePosition = null);

/// <summary>
/// Full tournament view used by the tournament management screen,
/// bracket page, and historical tournament review page.
/// </summary>
public sealed record TournamentSnapshot(
    TournamentSummary Tournament,
    IReadOnlyList<TournamentPlayer> Players,
    IReadOnlyList<TournamentStanding> Standings,
    IReadOnlyList<TournamentMatch> Matches);