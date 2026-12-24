using BeybladeTournamentServer.TournamentLogic;
using Microsoft.Data.Sqlite;

namespace BeybladeTournamentServer.Services;

/// <summary>Saves the answer of <see cref="MatchQueue"/>. Call it after anything that opens or finishes matches.</summary>
internal static class StadiumAssigner
{
    public static async Task AssignAsync(
        SqliteConnection connection,
        SqliteTransaction tx,
        long tournamentId,
        CancellationToken cancellationToken)
    {
        await using var countCommand = new SqliteCommand(
            "SELECT stadium_count FROM tournaments WHERE id = @tournamentId;", connection, tx);
        countCommand.Parameters.AddWithValue("@tournamentId", tournamentId);
        var stadiumCount = Convert.ToInt32(await countCommand.ExecuteScalarAsync(cancellationToken));

        var open = new List<OpenMatch>();
        await using (var select = new SqliteCommand(
            """
            SELECT id, stage, round_number, bracket_slot, stadium
            FROM matches
            WHERE tournament_id = @tournamentId AND is_completed = 0 AND player2_entry_id IS NOT NULL;
            """,
            connection,
            tx))
        {
            select.Parameters.AddWithValue("@tournamentId", tournamentId);
            await using var reader = await select.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                open.Add(new OpenMatch(
                    reader.GetInt64(0),
                    reader.GetString(1),
                    reader.GetInt32(2),
                    reader.GetInt32(3),
                    reader.IsDBNull(4) ? null : reader.GetInt32(4)));
            }
        }

        var assigned = MatchQueue.Assign(open, stadiumCount);
        foreach (var match in open.Where(match => assigned[match.Id] != match.Stadium))
        {
            await using var update = new SqliteCommand(
                "UPDATE matches SET stadium = @stadium WHERE id = @id;", connection, tx);
            update.Parameters.AddWithValue("@stadium", (object?)assigned[match.Id] ?? DBNull.Value);
            update.Parameters.AddWithValue("@id", match.Id);
            await update.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    /// <summary>For events started before stadiums existed.</summary>
    public static async Task AssignAllAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        var ids = new List<long>();
        await using (var select = new SqliteCommand("SELECT id FROM tournaments WHERE status <> 'Completed';", connection))
        await using (var reader = await select.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken)) ids.Add(reader.GetInt64(0));
        }

        await using var tx = await TournamentDbAccess.BeginTransactionAsync(connection, cancellationToken);
        foreach (var id in ids) await AssignAsync(connection, tx, id, cancellationToken);
        await tx.CommitAsync(cancellationToken);
    }
}
