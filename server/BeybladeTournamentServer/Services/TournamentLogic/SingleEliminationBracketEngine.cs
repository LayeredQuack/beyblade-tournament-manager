namespace BeybladeTournamentServer.TournamentLogic;

public sealed record CompletedBracketMatch(
    int BracketSlot,
    long WinnerEntryId,
    long? LoserEntryId);

public sealed class SingleEliminationBracketEngine
{
    /// <summary>
    /// Creates the first bracket round.
    ///
    /// entryIdsInSeedOrder must be ordered from strongest seed to weakest seed.
    /// For a Swiss top cut, use final Swiss standings order.
    /// For direct elimination, use the tournament's initial seed order.
    /// </summary>
    public IReadOnlyList<PlannedMatch> CreateOpeningRound(
        IReadOnlyList<long> entryIdsInSeedOrder)
    {
        if (entryIdsInSeedOrder.Count < 2)
        {
            throw new InvalidOperationException(
                "At least two players are required for single elimination.");
        }

        var bracketSize = GetNextPowerOfTwo(entryIdsInSeedOrder.Count);
        var bracketSeedOrder = BuildBracketSeedOrder(bracketSize);

        var seededSlots = bracketSeedOrder
            .Select(seedNumber =>
                seedNumber <= entryIdsInSeedOrder.Count
                    ? (long?)entryIdsInSeedOrder[seedNumber - 1]
                    : null)
            .ToList();

        var plannedMatches = new List<PlannedMatch>();
        var bracketSlot = 1;

        for (var index = 0; index < seededSlots.Count; index += 2)
        {
            var player1EntryId = seededSlots[index];
            var player2EntryId = seededSlots[index + 1];

            // This should not normally occur because empty seeds are placed
            // opposite occupied high seeds, but it keeps the engine safe.
            if (player1EntryId is null && player2EntryId is null)
            {
                continue;
            }

            // Ensure player1 is always the occupied slot for database storage.
            if (player1EntryId is null)
            {
                (player1EntryId, player2EntryId) =
                    (player2EntryId, player1EntryId);
            }

            plannedMatches.Add(new PlannedMatch(
                Stage: "TopCut",
                RoundNumber: 1,
                BracketSlot: bracketSlot++,
                Player1EntryId: player1EntryId!.Value,
                Player2EntryId: player2EntryId,
                IsBye: player2EntryId is null));
        }

        return plannedMatches;
    }

    /// <summary>
    /// Creates the following top-cut round by pairing winners in bracket order.
    /// For example, winners of slots 1 and 2 play each other.
    /// </summary>
    public IReadOnlyList<PlannedMatch> CreateNextRound(
        int nextRoundNumber,
        IReadOnlyCollection<CompletedBracketMatch> completedCurrentRound)
    {
        var winnersInBracketOrder = completedCurrentRound
            .OrderBy(match => match.BracketSlot)
            .ToList();

        if (winnersInBracketOrder.Count < 2)
        {
            throw new InvalidOperationException(
                "A new elimination round requires at least two prior-round winners.");
        }

        if (winnersInBracketOrder.Count % 2 != 0)
        {
            throw new InvalidOperationException(
                "Completed bracket winners must be divisible into pairs.");
        }

        var plannedMatches = new List<PlannedMatch>();
        var bracketSlot = 1;

        for (var index = 0; index < winnersInBracketOrder.Count; index += 2)
        {
            plannedMatches.Add(new PlannedMatch(
                Stage: "TopCut",
                RoundNumber: nextRoundNumber,
                BracketSlot: bracketSlot++,
                Player1EntryId: winnersInBracketOrder[index].WinnerEntryId,
                Player2EntryId: winnersInBracketOrder[index + 1].WinnerEntryId,
                IsBye: false));
        }

        return plannedMatches;
    }

    /// <summary>
    /// Creates a third-place playoff from the two semifinal losers.
    ///
    /// Call this only after both semifinal matches are complete.
    /// </summary>
    public PlannedMatch CreateThirdPlaceMatch(
        int roundNumber,
        IReadOnlyCollection<CompletedBracketMatch> completedSemifinals)
    {
        var semifinalMatches = completedSemifinals
            .OrderBy(match => match.BracketSlot)
            .ToList();

        if (semifinalMatches.Count != 2)
        {
            throw new InvalidOperationException(
                "A third-place playoff requires exactly two completed semifinal matches.");
        }

        if (semifinalMatches.Any(match => match.LoserEntryId is null))
        {
            throw new InvalidOperationException(
                "A third-place playoff cannot be created from a bye.");
        }

        return new PlannedMatch(
            Stage: "ThirdPlace",
            RoundNumber: roundNumber,
            BracketSlot: 1,
            Player1EntryId: semifinalMatches[0].LoserEntryId!.Value,
            Player2EntryId: semifinalMatches[1].LoserEntryId!.Value,
            IsBye: false);
    }

    private static int GetNextPowerOfTwo(int playerCount)
    {
        var bracketSize = 1;

        while (bracketSize < playerCount)
        {
            bracketSize *= 2;
        }

        return bracketSize;
    }

    /// <summary>
    /// Produces standard bracket slot seed order.
    ///
    /// Examples:
    /// 2 slots:  [1, 2]
    /// 4 slots:  [1, 4, 2, 3]
    /// 8 slots:  [1, 8, 4, 5, 2, 7, 3, 6]
    /// </summary>
    private static IReadOnlyList<int> BuildBracketSeedOrder(int bracketSize)
    {
        var seeds = new List<int> { 1, 2 };
        var currentSize = 2;

        while (currentSize < bracketSize)
        {
            currentSize *= 2;

            var expandedSeeds = new List<int>(currentSize);

            foreach (var seed in seeds)
            {
                expandedSeeds.Add(seed);
                expandedSeeds.Add((currentSize + 1) - seed);
            }

            seeds = expandedSeeds;
        }

        return seeds;
    }
}