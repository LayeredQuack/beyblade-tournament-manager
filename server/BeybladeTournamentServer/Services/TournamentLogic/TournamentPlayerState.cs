namespace BeybladeTournamentServer.TournamentLogic;

/// <summary>
/// Tournament-specific player state used for pairing and bracket generation.
/// EntryId corresponds to tournament_entries.id.
/// </summary>
public sealed record TournamentPlayerState(
    long EntryId,
    int Seed,
    int Wins,
    int Losses,
    int Byes,
    int PointsGiven,
    int PointsReceived,
    bool IsEliminated,
    bool IsDropped = false)
{
    public int PointDifferential => PointsGiven - PointsReceived;
}