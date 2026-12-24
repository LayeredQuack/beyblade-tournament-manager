using System.Globalization;
using System.Text.Json;
using BeybladeTournamentServer.SocketMessage;
using Microsoft.Data.Sqlite;

namespace BeybladeTournamentServer.Services;

/// <summary>
/// Remembers who changed what in a tournament and can take the newest change back. Changes are
/// undone one at a time, newest first, because later rounds are built on earlier results.
/// </summary>
public sealed class ChangeLogService(TournamentDbAccess db, ILogger<ChangeLogService> logger)
{
    private const int MaxListed = 200;
    private const int UndoDays = 30;

    /// <summary>Call before a change. Null means the tournament does not exist.</summary>
    public async Task<string?> CaptureAsync(long tournamentId, CancellationToken cancellationToken = default)
    {
        await using var connection = await db.OpenConnectionAsync(cancellationToken);
        var state = await TournamentStateCopy.ReadAsync(connection, null, tournamentId, cancellationToken);
        return state is null ? null : JsonSerializer.Serialize(state);
    }

    /// <param name="before">What <see cref="CaptureAsync"/> returned; null if the change cannot be undone.</param>
    public async Task RecordAsync(
        long tournamentId,
        string operatorName,
        string description,
        string? before,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await db.OpenConnectionAsync(cancellationToken);
        await InsertAsync(connection, null, tournamentId, operatorName, description, before, cancellationToken);

        // The log itself is kept forever; only the copies needed for undo are dropped, to keep the database small.
        await using var forget = new SqliteCommand(
            "UPDATE tournament_changes SET before_json = NULL WHERE before_json IS NOT NULL AND created_at < @limit;",
            connection);
        forget.Parameters.AddWithValue("@limit", DateTimeOffset.UtcNow.AddDays(-UndoDays).ToString("o"));
        await forget.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<TournamentChangesLoadedResponsePayload> GetAsync(
        long tournamentId,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await db.OpenConnectionAsync(cancellationToken);
        var newestUndoable = await FindNewestUndoableAsync(connection, null, tournamentId, cancellationToken);

        await using var command = new SqliteCommand(
            """
            SELECT id, created_at, operator_name, description, undone_at, undone_by
            FROM tournament_changes
            WHERE tournament_id = @tournamentId
            ORDER BY id DESC
            LIMIT @limit;
            """,
            connection);
        command.Parameters.AddWithValue("@tournamentId", tournamentId);
        command.Parameters.AddWithValue("@limit", MaxListed);

        var changes = new List<TournamentChangeEntry>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var id = reader.GetInt64(0);
            changes.Add(new TournamentChangeEntry(
                Id: id,
                CreatedAt: ParseTime(reader.GetString(1)),
                OperatorName: reader.GetString(2),
                Description: reader.GetString(3),
                CanUndo: id == newestUndoable,
                UndoneAt: reader.IsDBNull(4) ? null : ParseTime(reader.GetString(4)),
                UndoneBy: reader.IsDBNull(5) ? null : reader.GetString(5)));
        }

        return new TournamentChangesLoadedResponsePayload(tournamentId, changes);
    }

    public async Task UndoAsync(
        long tournamentId,
        long changeId,
        string operatorName,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await db.OpenConnectionAsync(cancellationToken);
        await using var tx = await TournamentDbAccess.BeginTransactionAsync(connection, cancellationToken);

        if (await FindNewestUndoableAsync(connection, tx, tournamentId, cancellationToken) != changeId)
        {
            throw new InvalidOperationException(
                "Only the newest change can be undone, and something has changed since. Check the list and try again.");
        }

        var (description, before) = await LoadAsync(connection, tx, changeId, cancellationToken);
        var target = JsonSerializer.Deserialize<TournamentStateCopy>(before)
            ?? throw new InvalidOperationException("This change was saved without the details needed to undo it.");
        var current = await TournamentStateCopy.ReadAsync(connection, tx, tournamentId, cancellationToken)
            ?? throw new KeyNotFoundException($"Tournament with ID {tournamentId} not found.");
        await RefuseIfRewardsWereQueuedAsync(connection, tx, tournamentId, current, target, cancellationToken);

        await target.WriteAsync(connection, tx, tournamentId, cancellationToken);
        await PlayerStatistics.RecalculateCareersAsync(connection, tx, cancellationToken);
        await StadiumAssigner.AssignAsync(connection, tx, tournamentId, cancellationToken);

        await using (var mark = new SqliteCommand(
            "UPDATE tournament_changes SET undone_at = @now, undone_by = @by, before_json = NULL WHERE id = @id;", connection, tx))
        {
            mark.Parameters.AddWithValue("@now", DateTimeOffset.UtcNow.ToString("o"));
            mark.Parameters.AddWithValue("@by", operatorName);
            mark.Parameters.AddWithValue("@id", changeId);
            await mark.ExecuteNonQueryAsync(cancellationToken);
        }

        await InsertAsync(connection, tx, tournamentId, operatorName, $"Undid: {description}", null, cancellationToken);
        await tx.CommitAsync(cancellationToken);
        logger.LogInformation("Undid change {ChangeId} of tournament {TournamentId}.", changeId, tournamentId);
    }

    /// <summary>Once QuackStudio has been told who won a round, those winners are final. See MatchResultService.</summary>
    private static async Task RefuseIfRewardsWereQueuedAsync(
        SqliteConnection connection,
        SqliteTransaction tx,
        long tournamentId,
        TournamentStateCopy current,
        TournamentStateCopy target,
        CancellationToken cancellationToken)
    {
        var winnersNow = current.TopCutWinnersByRound();
        var winnersAfter = target.TopCutWinnersByRound();
        foreach (var round in winnersNow.Where(round => !round.ToHashSet().SetEquals(winnersAfter[round.Key])))
        {
            await using var command = new SqliteCommand(
                "SELECT COUNT(*) FROM rest_notification_outbox WHERE event_key = @key;", connection, tx);
            command.Parameters.AddWithValue("@key", $"round-winners:{tournamentId}:{round.Key}");
            if (Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken)) > 0)
            {
                throw new InvalidOperationException(
                    "This cannot be undone because the round winner rewards have already been queued for QuackStudio.");
            }
        }
    }

    private static async Task<long?> FindNewestUndoableAsync(
        SqliteConnection connection,
        SqliteTransaction? tx,
        long tournamentId,
        CancellationToken cancellationToken)
    {
        await using var command = new SqliteCommand(
            """
            SELECT MAX(id) FROM tournament_changes
            WHERE tournament_id = @tournamentId AND undone_at IS NULL AND before_json IS NOT NULL;
            """,
            connection,
            tx);
        command.Parameters.AddWithValue("@tournamentId", tournamentId);
        return await command.ExecuteScalarAsync(cancellationToken) is long id ? id : null;
    }

    private static async Task<(string Description, string Before)> LoadAsync(
        SqliteConnection connection,
        SqliteTransaction tx,
        long changeId,
        CancellationToken cancellationToken)
    {
        await using var command = new SqliteCommand(
            "SELECT description, before_json FROM tournament_changes WHERE id = @id;", connection, tx);
        command.Parameters.AddWithValue("@id", changeId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        await reader.ReadAsync(cancellationToken);
        return (reader.GetString(0), reader.GetString(1));
    }

    private static async Task InsertAsync(
        SqliteConnection connection,
        SqliteTransaction? tx,
        long tournamentId,
        string operatorName,
        string description,
        string? before,
        CancellationToken cancellationToken)
    {
        await using var command = new SqliteCommand(
            """
            INSERT INTO tournament_changes (tournament_id, created_at, operator_name, description, before_json)
            VALUES (@tournamentId, @createdAt, @operatorName, @description, @before);
            """,
            connection,
            tx);
        command.Parameters.AddWithValue("@tournamentId", tournamentId);
        command.Parameters.AddWithValue("@createdAt", DateTimeOffset.UtcNow.ToString("o"));
        command.Parameters.AddWithValue("@operatorName", operatorName);
        command.Parameters.AddWithValue("@description", description);
        command.Parameters.AddWithValue("@before", (object?)before ?? DBNull.Value);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static DateTimeOffset ParseTime(string value) =>
        DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);
}
