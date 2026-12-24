namespace BeybladeTournamentServer.TournamentLogic;

public sealed class SwissPairingEngine
{
    public IReadOnlyList<PlannedMatch> CreateRoundOne(
        IReadOnlyCollection<TournamentPlayerState> players)
    {
        var activePlayers = GetActivePlayers(players);

        if (activePlayers.Count < 2)
        {
            throw new InvalidOperationException(
                "At least two active players are required to create a Swiss round.");
        }

        var orderedPlayers = activePlayers
            .OrderBy(player => player.Seed)
            .ToList();

        var plannedMatches = new List<PlannedMatch>();

        AddRoundOneByeIfNeeded(orderedPlayers, plannedMatches);

        var half = orderedPlayers.Count / 2;
        var bracketSlot = 1;

        for (var index = 0; index < half; index++)
        {
            plannedMatches.Add(new PlannedMatch(
                Stage: "Swiss",
                RoundNumber: 1,
                BracketSlot: bracketSlot++,
                Player1EntryId: orderedPlayers[index].EntryId,
                Player2EntryId: orderedPlayers[index + half].EntryId,
                IsBye: false));
        }

        return plannedMatches;
    }

    public IReadOnlyList<PlannedMatch> CreateNextRound(
        int roundNumber,
        IReadOnlyCollection<TournamentPlayerState> players,
        IReadOnlySet<OpponentPair> priorOpponents)
    {
        if (roundNumber < 2)
        {
            throw new InvalidOperationException(
                "Subsequent Swiss rounds must have a round number of at least two.");
        }

        var activePlayers = GetActivePlayers(players);

        if (activePlayers.Count < 2)
        {
            throw new InvalidOperationException(
                "At least two active players are required to create a Swiss round.");
        }

        var plannedMatches = new List<PlannedMatch>();

        AddSubsequentRoundByeIfNeeded(
            activePlayers,
            roundNumber,
            plannedMatches);

        var unpairedPlayers = activePlayers
            .OrderByDescending(player => player.Wins)
            .ThenBy(player => player.Losses)
            .ThenByDescending(player => player.PointDifferential)
            .ThenByDescending(player => player.PointsGiven)
            .ThenBy(player => player.Seed)
            .ToList();

        var bracketSlot = plannedMatches.Count + 1;

        if (TryPairWithoutRematches(unpairedPlayers, priorOpponents) is { } pairs)
        {
            foreach (var (first, second) in pairs)
            {
                plannedMatches.Add(new PlannedMatch(
                    Stage: "Swiss",
                    RoundNumber: roundNumber,
                    BracketSlot: bracketSlot++,
                    Player1EntryId: first.EntryId,
                    Player2EntryId: second.EntryId,
                    IsBye: false));
            }

            return plannedMatches;
        }

        // No rematch-free round exists, so pair top-down and accept a rematch.
        while (unpairedPlayers.Count > 0)
        {
            var player1 = unpairedPlayers[0];
            unpairedPlayers.RemoveAt(0);

            var opponentIndex = unpairedPlayers.FindIndex(player2 =>
                !priorOpponents.Contains(
                    OpponentPair.Create(
                        player1.EntryId,
                        player2.EntryId)));

            // If every remaining player has already played player1,
            // allow a rematch rather than leaving someone unpaired.
            if (opponentIndex < 0)
            {
                opponentIndex = 0;
            }

            var player2 = unpairedPlayers[opponentIndex];
            unpairedPlayers.RemoveAt(opponentIndex);

            plannedMatches.Add(new PlannedMatch(
                Stage: "Swiss",
                RoundNumber: roundNumber,
                BracketSlot: bracketSlot++,
                Player1EntryId: player1.EntryId,
                Player2EntryId: player2.EntryId,
                IsBye: false));
        }

        return plannedMatches;
    }

    /// <summary>
    /// Pairs each player with the closest-ranked opponent they have not faced, revisiting
    /// earlier choices when the players left at the bottom have already met. Returns null
    /// when no such pairing exists (or none is found within a bounded search).
    /// </summary>
    private static List<(TournamentPlayerState, TournamentPlayerState)>? TryPairWithoutRematches(
        IReadOnlyList<TournamentPlayerState> ranked,
        IReadOnlySet<OpponentPair> priorOpponents)
    {
        var pairs = new List<(TournamentPlayerState, TournamentPlayerState)>(ranked.Count / 2);
        var used = new bool[ranked.Count];
        var remainingSteps = 50_000;

        bool Pair()
        {
            var first = Array.IndexOf(used, false);
            if (first < 0) return true;
            used[first] = true;

            for (var second = first + 1; second < ranked.Count; second++)
            {
                if (used[second] || priorOpponents.Contains(
                        OpponentPair.Create(ranked[first].EntryId, ranked[second].EntryId)))
                {
                    continue;
                }

                if (--remainingSteps < 0) break;
                used[second] = true;
                pairs.Add((ranked[first], ranked[second]));
                if (Pair()) return true;
                pairs.RemoveAt(pairs.Count - 1);
                used[second] = false;
            }

            used[first] = false;
            return false;
        }

        return Pair() ? pairs : null;
    }

    private static List<TournamentPlayerState> GetActivePlayers(
        IReadOnlyCollection<TournamentPlayerState> players)
    {
        return players
            .Where(player => !player.IsEliminated && !player.IsDropped)
            .ToList();
    }

    private static void AddRoundOneByeIfNeeded(
        List<TournamentPlayerState> orderedPlayers,
        List<PlannedMatch> plannedMatches)
    {
        if (orderedPlayers.Count % 2 == 0)
        {
            return;
        }

        // In Round 1, the highest numeric seed receives the bye.
        var byeRecipient = orderedPlayers[^1];
        orderedPlayers.RemoveAt(orderedPlayers.Count - 1);
        plannedMatches.Add(AutomaticByeHandler.SwissBye(1, byeRecipient.EntryId));
    }

    private static void AddSubsequentRoundByeIfNeeded(
        List<TournamentPlayerState> activePlayers,
        int roundNumber,
        List<PlannedMatch> plannedMatches)
    {
        if (activePlayers.Count % 2 == 0)
        {
            return;
        }

        // Prefer a player with the fewest previous byes.
        // Among equally eligible players, select the lowest-ranked player.
        var byeRecipient = activePlayers
            .OrderBy(player => player.Byes)
            .ThenBy(player => player.Wins)
            .ThenByDescending(player => player.Losses)
            .ThenBy(player => player.PointDifferential)
            .ThenByDescending(player => player.Seed)
            .First();

        activePlayers.Remove(byeRecipient);
        plannedMatches.Add(AutomaticByeHandler.SwissBye(roundNumber, byeRecipient.EntryId));
    }
}