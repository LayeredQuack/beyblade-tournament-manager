namespace BeybladeTournamentServer.TournamentLogic;

/// <summary>
/// Normalized pair of tournament entry IDs used to prevent Swiss rematches.
/// </summary>
public readonly record struct OpponentPair(
    long LowerEntryId,
    long HigherEntryId)
{
    public static OpponentPair Create(long firstEntryId, long secondEntryId)
    {
        return firstEntryId <= secondEntryId
            ? new OpponentPair(firstEntryId, secondEntryId)
            : new OpponentPair(secondEntryId, firstEntryId);
    }
}