namespace BeybladeTournamentServer.TournamentLogic;

/// <summary>Everything the progression rules need to know about a tournament.</summary>
/// <param name="PlayersInStandingsOrder">Every entry, including dropped ones, best placed first.</param>
public sealed record ProgressionState(
    string Status,
    int SwissRoundsTotal,
    int CurrentRound,
    int TopCutSize,
    bool IncludeThirdPlaceMatch,
    IReadOnlyList<TournamentPlayerState> PlayersInStandingsOrder,
    IReadOnlyList<RecordedMatch> Matches);

/// <summary>A saved match. A bye has no second player; a voided match also has no winner.</summary>
public sealed record RecordedMatch(
    string Stage,
    int RoundNumber,
    int BracketSlot,
    long Player1EntryId,
    long? Player2EntryId,
    long? WinnerEntryId,
    bool IsCompleted);

/// <summary>What should happen to a tournament next.</summary>
public abstract record ProgressionStep
{
    private ProgressionStep() { }

    /// <summary>Nothing to do yet, for example because a match is unfinished.</summary>
    public sealed record Wait(string Reason) : ProgressionStep;

    /// <summary>The next round already exists; the tournament only has to point at it.</summary>
    public sealed record MoveTo(string Status, int RoundNumber) : ProgressionStep;

    /// <summary>Create these matches and make their round the current one.</summary>
    /// <param name="EliminatedEntryIds">Players who missed the top cut.</param>
    public sealed record StartRound(
        string Status,
        int RoundNumber,
        IReadOnlyList<PlannedMatch> Matches,
        IReadOnlyList<long> EliminatedEntryIds) : ProgressionStep;

    /// <summary>The event is over.</summary>
    public sealed record Finish(string Reason) : ProgressionStep;
}
