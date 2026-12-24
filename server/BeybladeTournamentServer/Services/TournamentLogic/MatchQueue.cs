using BeybladeTournamentServer.SocketMessage;

namespace BeybladeTournamentServer.TournamentLogic;

/// <summary>A match that can be played now.</summary>
public sealed record OpenMatch(long Id, string Stage, int RoundNumber, int BracketSlot, int? Stadium);

/// <summary>Decides which match is played where. Matches keep their stadium until they are finished.</summary>
public static class MatchQueue
{
    /// <summary>The order in which matches are called. Third place is decided before the final.</summary>
    public static IOrderedEnumerable<OpenMatch> InPlayingOrder(IEnumerable<OpenMatch> matches) =>
        matches
            .OrderBy(match => match.RoundNumber)
            .ThenBy(match => match.Stage == MatchStageValues.ThirdPlace ? 0 : 1)
            .ThenBy(match => match.BracketSlot)
            .ThenBy(match => match.Id);

    /// <summary>
    /// Returns the stadium of every open match, or null while it waits. The final waits for the
    /// third-place match even when a stadium is free, so that everyone can watch it.
    /// </summary>
    public static IReadOnlyDictionary<long, int?> Assign(IReadOnlyCollection<OpenMatch> openMatches, int stadiumCount)
    {
        var result = new Dictionary<long, int?>();
        var taken = new HashSet<int>();
        foreach (var match in InPlayingOrder(openMatches))
        {
            var keeps = match.Stadium is >= 1 && match.Stadium <= stadiumCount && taken.Add(match.Stadium.Value);
            result[match.Id] = keeps ? match.Stadium : null;
        }

        var free = new Queue<int>(Enumerable.Range(1, stadiumCount).Where(stadium => !taken.Contains(stadium)));
        var thirdPlaceOpen = openMatches.Any(match => match.Stage == MatchStageValues.ThirdPlace);
        foreach (var match in InPlayingOrder(openMatches).Where(match => result[match.Id] is null))
        {
            if (thirdPlaceOpen && match.Stage == MatchStageValues.TopCut) continue;
            if (!free.TryDequeue(out var stadium)) break;
            result[match.Id] = stadium;
        }

        return result;
    }
}
