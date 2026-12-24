using BeybladeTournamentServer.SocketMessage;

namespace BeybladeTournamentServer.Services;

/// <summary>Words the change log in terms the operator recognises.</summary>
internal static class ChangeDescriptions
{
    public static string Result(TournamentSnapshot? before, TournamentSnapshot after, long matchId)
    {
        var old = before?.Matches.FirstOrDefault(match => match.Id == matchId);
        var now = after.Matches.FirstOrDefault(match => match.Id == matchId);
        if (now is null) return $"Match {matchId} result";

        var score = $"{now.Player1.DisplayName} {now.Player1Points}–{now.Player2Points} {now.Player2?.DisplayName}";
        return old is { IsCompleted: true }
            ? $"Corrected {score}, was {old.Player1Points}–{old.Player2Points} ({Stage(now, after)})"
            : $"{score} ({Stage(now, after)})";
    }

    public static string Combo(TournamentSnapshot after, long matchId, long entryId)
    {
        var match = after.Matches.FirstOrDefault(item => item.Id == matchId);
        var stage = match is null ? "" : $" ({Stage(match, after)})";
        return $"Beyblades of {Name(after, entryId)}{stage}";
    }

    public static string Dropped(TournamentSnapshot after, long entryId) => $"Dropped {Name(after, entryId)}";

    public static string Swapped(TournamentSnapshot? before, TournamentSnapshot after, long entryId) =>
        $"Swapped {(before is null ? "a blader" : Name(before, entryId))} for {Name(after, entryId)}";

    public static string Settings(TournamentSnapshot? before, TournamentSnapshot after)
    {
        if (before is null) return "Changed the settings";
        var (old, now) = (before.Tournament, after.Tournament);
        var changes = new List<string>();
        if (old.Name != now.Name) changes.Add($"name to {now.Name}");
        if (old.SwissRoundsTotal != now.SwissRoundsTotal) changes.Add($"Swiss rounds from {old.SwissRoundsTotal} to {now.SwissRoundsTotal}");
        if (old.TopCutSize != now.TopCutSize) changes.Add($"top cut from {old.TopCutSize} to {now.TopCutSize}");
        if (old.StadiumCount != now.StadiumCount) changes.Add($"stadiums from {old.StadiumCount} to {now.StadiumCount}");
        if (old.IncludeThirdPlaceMatch != now.IncludeThirdPlaceMatch)
        {
            changes.Add(now.IncludeThirdPlaceMatch ? "added the 3rd-place match" : "removed the 3rd-place match");
        }

        return changes.Count == 0 ? "Saved the settings without changes" : "Changed settings: " + string.Join(", ", changes);
    }

    private static string Name(TournamentSnapshot snapshot, long entryId) =>
        snapshot.Players.FirstOrDefault(player => player.EntryId == entryId)?.DisplayName ?? "a blader";

    private static string Stage(TournamentMatch match, TournamentSnapshot snapshot)
    {
        if (match.Stage == MatchStageValues.Swiss) return $"Swiss round {match.RoundNumber}";
        if (match.Stage == MatchStageValues.ThirdPlace) return "3rd place";
        var bracketSize = snapshot.Matches.Count(item => item.Stage == MatchStageValues.TopCut && item.RoundNumber == 1);
        return (bracketSize >> (match.RoundNumber - 1)) switch
        {
            1 => "final",
            2 => "semifinal",
            4 => "quarterfinal",
            var count => $"top {count * 2}"
        };
    }
}
