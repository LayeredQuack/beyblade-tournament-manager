using System;
using System.Collections.Generic;

namespace BeybladeTournamentServer.SocketMessage;

/// <summary>Payload for: get-blader-profile</summary>
public sealed record GetBladerProfileRequestPayload(long PlayerId);

/// <summary>Career finishes, by points scored.</summary>
public sealed record FinishTotals(int ThreePoint, int TwoPoint, int OnePoint);

/// <summary>Career record against one opponent. Byes do not count.</summary>
public sealed record HeadToHeadRecord(
    long OpponentId,
    string OpponentName,
    string? OpponentPictureUrl,
    int Wins,
    int Losses,
    int PointsGiven,
    int PointsReceived);

/// <summary>How a combo has done in the matches it was brought to.</summary>
public sealed record ComboRecord(string Combo, int Wins, int Losses);

/// <summary>Placement is null while the tournament is still running.</summary>
public sealed record BladerTournamentResult(
    long TournamentId,
    string TournamentName,
    DateTimeOffset CreatedAt,
    int PlayerCount,
    int? Placement,
    bool IsChampion,
    int Wins,
    int Losses);

/// <summary>Payload for: blader-profile-loaded. Never includes contact information.</summary>
public sealed record BladerProfileLoadedResponsePayload(
    PlayerListItem Player,
    FinishTotals Finishes,
    IReadOnlyList<HeadToHeadRecord> Opponents,
    IReadOnlyList<ComboRecord> Combos,
    IReadOnlyList<BladerTournamentResult> Tournaments);
