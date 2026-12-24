using BeybladeTournamentServer.SocketMessage;

namespace BeybladeTournamentServer.TournamentLogic;

/// <summary>
/// The rules for moving a tournament forward: Swiss rounds, then the top cut, then the
/// champion. Pure decisions with no database access; <c>RoundProgressionService</c> loads the
/// state and carries out the returned step.
/// </summary>
public sealed class TournamentProgression(
    SwissPairingEngine swissEngine,
    SingleEliminationBracketEngine bracketEngine)
{
    public const string NothingToGenerate =
        "There is nothing to generate. The current round is incomplete or the next round already exists.";

    public ProgressionStep DecideNext(ProgressionState state) => state.Status switch
    {
        TournamentStatusValues.Swiss => AfterSwissRound(state),
        TournamentStatusValues.TopCut => AfterKnockoutRound(state),
        TournamentStatusValues.Completed =>
            new ProgressionStep.Wait("Cannot generate a round for a completed tournament."),
        _ => new ProgressionStep.Wait($"Cannot generate a round when tournament status is '{state.Status}'.")
    };

    /// <summary>
    /// Whether the knockout rounds after <paramref name="roundNumber"/> can be rebuilt.
    /// Byes and voided matches can; a match that was really played cannot.
    /// </summary>
    public static bool CanRewindKnockout(IEnumerable<RecordedMatch> matches, int roundNumber) =>
        !matches.Any(match =>
            match.Stage != MatchStageValues.Swiss &&
            match.RoundNumber > roundNumber &&
            match.IsCompleted &&
            match.Player2EntryId is not null);

    private ProgressionStep AfterSwissRound(ProgressionState state)
    {
        var round = $"Round {state.CurrentRound}";
        if (UnfinishedReason(
                Round(state, MatchStageValues.Swiss, state.CurrentRound),
                round,
                $"{round} has no matches to complete before generating the next round.") is { } reason)
        {
            return new ProgressionStep.Wait(reason);
        }

        // With fewer than two players left there is nobody to pair, so the event is over.
        if (state.PlayersInStandingsOrder.Count(player => !player.IsDropped) < 2)
        {
            return new ProgressionStep.Finish("fewer than two players remain");
        }

        return state.CurrentRound < state.SwissRoundsTotal
            ? NextSwissRound(state)
            : FinishSwiss(state);
    }

    private ProgressionStep NextSwissRound(ProgressionState state)
    {
        var roundNumber = state.CurrentRound + 1;
        if (Round(state, MatchStageValues.Swiss, roundNumber).Count > 0)
        {
            return new ProgressionStep.MoveTo(TournamentStatusValues.Swiss, roundNumber);
        }

        var priorOpponents = state.Matches
            .Where(match => match.Player2EntryId is not null)
            .Select(match => OpponentPair.Create(match.Player1EntryId, match.Player2EntryId!.Value))
            .ToHashSet();

        return new ProgressionStep.StartRound(
            TournamentStatusValues.Swiss,
            roundNumber,
            swissEngine.CreateNextRound(roundNumber, state.PlayersInStandingsOrder, priorOpponents),
            EliminatedEntryIds: []);
    }

    private ProgressionStep FinishSwiss(ProgressionState state)
    {
        if (Round(state, MatchStageValues.TopCut, 1).Count > 0)
        {
            return new ProgressionStep.MoveTo(TournamentStatusValues.TopCut, 1);
        }

        if (state.TopCutSize < 2)
        {
            return new ProgressionStep.Finish("the last Swiss round is complete and there is no top cut");
        }

        var ranked = state.PlayersInStandingsOrder
            .Where(player => !player.IsDropped)
            .Select(player => player.EntryId)
            .ToList();

        return new ProgressionStep.StartRound(
            TournamentStatusValues.TopCut,
            RoundNumber: 1,
            bracketEngine.CreateOpeningRound(ranked.Take(state.TopCutSize).ToList()),
            EliminatedEntryIds: ranked.Skip(state.TopCutSize).ToList());
    }

    private ProgressionStep AfterKnockoutRound(ProgressionState state)
    {
        var round = $"Knockout round {state.CurrentRound}";
        if (UnfinishedReason(
                Round(state, MatchStageValues.TopCut, state.CurrentRound),
                round,
                $"{round} has no matches to complete.") is { } reason)
        {
            return new ProgressionStep.Wait(reason);
        }

        var completed = CompletedBracketRound(state, state.CurrentRound);
        if (completed.Count == 0)
        {
            return new ProgressionStep.Finish("no players remain in the bracket");
        }

        // The final is the last round of the original bracket, not simply a round with one
        // match: dropped players can leave a semifinal round with a single survivor.
        var finalRound = KnockoutRoundCount(state);
        return state.CurrentRound < finalRound
            ? NextKnockoutRound(state, completed, finalRound)
            : AfterFinal(state);
    }

    private ProgressionStep NextKnockoutRound(
        ProgressionState state,
        IReadOnlyList<CompletedBracketMatch> completed,
        int finalRound)
    {
        var roundNumber = state.CurrentRound + 1;
        if (Round(state, MatchStageValues.TopCut, roundNumber).Count > 0)
        {
            return new ProgressionStep.MoveTo(TournamentStatusValues.TopCut, roundNumber);
        }

        var matches = AutomaticByeHandler.CollapseDroppedSides(
            bracketEngine.CreateNextRound(roundNumber, completed), DroppedEntryIds(state));
        if (matches.Count == 0)
        {
            return new ProgressionStep.Finish("every player left in the bracket has dropped");
        }

        return new ProgressionStep.StartRound(
            TournamentStatusValues.TopCut,
            roundNumber,
            roundNumber == finalRound ? [.. matches, .. ThirdPlaceMatch(state, roundNumber)] : matches,
            EliminatedEntryIds: []);
    }

    private ProgressionStep AfterFinal(ProgressionState state)
    {
        var thirdPlace = Round(state, MatchStageValues.ThirdPlace, state.CurrentRound);
        if (state.IncludeThirdPlaceMatch && thirdPlace.Any(match => !match.IsCompleted))
        {
            return new ProgressionStep.Wait(NothingToGenerate);
        }

        // Normally the third-place match is created together with the final.
        var missing = ThirdPlaceMatch(state, state.CurrentRound);
        return missing.Count > 0
            ? new ProgressionStep.StartRound(TournamentStatusValues.TopCut, state.CurrentRound, missing, [])
            : new ProgressionStep.Finish("the final is complete");
    }

    /// <summary>The playoff between the beaten semifinalists, or nothing if there should not be one.</summary>
    private IReadOnlyList<PlannedMatch> ThirdPlaceMatch(ProgressionState state, int finalRound)
    {
        var semifinals = CompletedBracketRound(state, finalRound - 1);
        if (!state.IncludeThirdPlaceMatch ||
            Round(state, MatchStageValues.ThirdPlace, finalRound).Count > 0 ||
            semifinals.Count != 2 ||
            semifinals.Any(match => match.LoserEntryId is null))
        {
            return [];
        }

        return AutomaticByeHandler.CollapseDroppedSides(
            [bracketEngine.CreateThirdPlaceMatch(finalRound, semifinals)], DroppedEntryIds(state));
    }

    private static string? UnfinishedReason(
        IReadOnlyList<RecordedMatch> round,
        string roundDescription,
        string noMatchesReason)
    {
        if (round.Count == 0) return noMatchesReason;

        var unfinished = round.Count(match => !match.IsCompleted);
        return unfinished == 0 ? null : $"{roundDescription} still has {unfinished} unfinished match(es).";
    }

    private static List<RecordedMatch> Round(ProgressionState state, string stage, int roundNumber) =>
        state.Matches.Where(match => match.Stage == stage && match.RoundNumber == roundNumber).ToList();

    private static List<CompletedBracketMatch> CompletedBracketRound(ProgressionState state, int roundNumber) =>
        Round(state, MatchStageValues.TopCut, roundNumber)
            .Where(match => match is { IsCompleted: true, WinnerEntryId: not null })
            .OrderBy(match => match.BracketSlot)
            .Select(match => new CompletedBracketMatch(
                match.BracketSlot,
                match.WinnerEntryId!.Value,
                match.Player2EntryId is null
                    ? null
                    : match.WinnerEntryId == match.Player1EntryId ? match.Player2EntryId : match.Player1EntryId))
            .ToList();

    private static HashSet<long> DroppedEntryIds(ProgressionState state) =>
        state.PlayersInStandingsOrder.Where(player => player.IsDropped).Select(player => player.EntryId).ToHashSet();

    private static int KnockoutRoundCount(ProgressionState state)
    {
        var openingSlots = Round(state, MatchStageValues.TopCut, 1).Select(match => match.BracketSlot).DefaultIfEmpty(1).Max();
        var rounds = 1;
        for (var slots = 1; slots < openingSlots; slots *= 2) rounds++;
        return rounds;
    }
}
