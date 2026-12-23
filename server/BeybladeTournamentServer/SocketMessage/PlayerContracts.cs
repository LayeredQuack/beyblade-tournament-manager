using System;

namespace BeybladeTournamentServer.SocketMessage;

/// <summary>
/// Basic player profile information.
/// </summary>
public sealed record PlayerProfile(
    long Id,
    string Username,
    string DisplayName,
    string? ContactInfo,
    string? ProfilePictureUrl,
    DateTimeOffset CreatedAt,
    bool IsDisabled);

/// <summary>
/// Server-calculated lifetime player statistics.
/// These values are derived from completed tournament and match data.
/// The client must not modify them directly.
/// </summary>
public sealed record PlayerRecord(
    int TournamentsPlayed,
    int TournamentsWon,
    int MatchWins,
    int MatchLosses,
    int Byes,
    int PointsGiven,
    int PointsReceived);

/// <summary>
/// Player information returned by player-list and player-management queries.
/// </summary>
public sealed record PlayerListItem(
    PlayerProfile Player,
    PlayerRecord Record);