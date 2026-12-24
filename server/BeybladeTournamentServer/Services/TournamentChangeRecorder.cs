using BeybladeTournamentServer.SocketMessage;

namespace BeybladeTournamentServer.Services;

/// <summary>
/// Runs a change to a tournament, logs it with an undo point, and backs up the database when the
/// event moves on. The change itself is already saved by then, so a problem here is only logged:
/// it must never look to the operator as if their result was lost.
/// </summary>
public sealed class TournamentChangeRecorder(
    TournamentQueryService query,
    ChangeLogService changes,
    BackupService backups,
    ILogger<TournamentChangeRecorder> logger)
{
    public async Task<TournamentSnapshot> RunAsync(
        long tournamentId,
        string operatorName,
        Func<Task<TournamentSnapshot>> change,
        Func<TournamentSnapshot?, TournamentSnapshot, string> describe,
        CancellationToken cancellationToken = default)
    {
        var undoPoint = await changes.CaptureAsync(tournamentId, cancellationToken);
        var before = undoPoint is null ? null : await query.GetTournamentAsync(tournamentId, cancellationToken);

        var after = await change();
        await FollowUpAsync(async () =>
        {
            await changes.RecordAsync(tournamentId, operatorName, describe(before, after), undoPoint, cancellationToken);
        });
        if (before is null || Position(before) != Position(after)) await BackUpAsync(after, cancellationToken);
        return after;
    }

    public async Task RecordStartAsync(
        TournamentSnapshot created,
        string operatorName,
        CancellationToken cancellationToken = default)
    {
        await FollowUpAsync(() => changes.RecordAsync(
            created.Tournament.Id,
            operatorName,
            $"Started the tournament with {created.Players.Count} bladers",
            before: null,
            cancellationToken));
        await BackUpAsync(created, cancellationToken);
    }

    public async Task<TournamentSnapshot> UndoAsync(
        long tournamentId,
        long changeId,
        string operatorName,
        CancellationToken cancellationToken = default)
    {
        await changes.UndoAsync(tournamentId, changeId, operatorName, cancellationToken);
        return (await query.GetTournamentAsync(tournamentId, cancellationToken))!;
    }

    private Task BackUpAsync(TournamentSnapshot snapshot, CancellationToken cancellationToken)
    {
        var (status, round) = Position(snapshot);
        var moment = status switch
        {
            TournamentStatusValues.Completed => "finished",
            TournamentStatusValues.TopCut => $"top cut round {round}",
            _ => $"Swiss round {round}"
        };
        return FollowUpAsync(() => backups.CreateAsync($"{snapshot.Tournament.Name} {moment}", cancellationToken));
    }

    private static (string Status, int Round) Position(TournamentSnapshot snapshot) =>
        (snapshot.Tournament.Status, snapshot.Tournament.CurrentRound);

    private async Task FollowUpAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "The change was saved, but its log entry or backup was not.");
        }
    }
}
