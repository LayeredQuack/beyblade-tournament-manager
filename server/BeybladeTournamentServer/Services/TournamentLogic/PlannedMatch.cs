namespace BeybladeTournamentServer.TournamentLogic;

/// <summary>
/// A match planned by tournament logic but not yet persisted.
/// </summary>
public sealed record PlannedMatch(
    string Stage,
    int RoundNumber,
    int BracketSlot,
    long Player1EntryId,
    long? Player2EntryId,
    bool IsBye);