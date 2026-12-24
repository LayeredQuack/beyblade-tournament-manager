using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace BeybladeTournamentServer.Services;

/// <summary>
/// An exact copy of one tournament's rows, taken before a change so that the change can be undone.
/// Rows are copied column by column, so new columns are included without changing this class.
/// </summary>
internal sealed record TournamentStateCopy(
    Dictionary<string, JsonElement> Tournament,
    List<Dictionary<string, JsonElement>> Entries,
    List<Dictionary<string, JsonElement>> RestEntrants,
    List<Dictionary<string, JsonElement>> Matches)
{
    private const string RestEntrantsOfTournament =
        "tournament_entry_id IN (SELECT id FROM tournament_entries WHERE tournament_id = @tournamentId)";

    /// <summary>Returns null if there is no such tournament.</summary>
    public static async Task<TournamentStateCopy?> ReadAsync(
        SqliteConnection connection,
        SqliteTransaction? tx,
        long tournamentId,
        CancellationToken cancellationToken)
    {
        Task<List<Dictionary<string, JsonElement>>> Rows(string table, string where) =>
            ReadRowsAsync(connection, tx, $"SELECT * FROM {table} WHERE {where};", tournamentId, cancellationToken);

        var tournament = (await Rows("tournaments", "id = @tournamentId")).SingleOrDefault();
        return tournament is null
            ? null
            : new TournamentStateCopy(
                tournament,
                await Rows("tournament_entries", "tournament_id = @tournamentId"),
                await Rows("tournament_rest_entrants", RestEntrantsOfTournament),
                await Rows("matches", "tournament_id = @tournamentId"));
    }

    /// <summary>Puts every row back. Roster entries are never added or removed after an event starts.</summary>
    public async Task WriteAsync(
        SqliteConnection connection,
        SqliteTransaction tx,
        long tournamentId,
        CancellationToken cancellationToken)
    {
        await using (var clear = new SqliteCommand("DELETE FROM matches WHERE tournament_id = @tournamentId;", connection, tx))
        {
            clear.Parameters.AddWithValue("@tournamentId", tournamentId);
            await clear.ExecuteNonQueryAsync(cancellationToken);
        }

        await WriteRowsAsync(connection, tx, "tournaments", "id", [Tournament], cancellationToken);
        await WriteRowsAsync(connection, tx, "tournament_entries", "id", Entries, cancellationToken);
        await WriteRowsAsync(connection, tx, "tournament_rest_entrants", "tournament_entry_id", RestEntrants, cancellationToken);
        await WriteRowsAsync(connection, tx, "matches", "id", Matches, cancellationToken);
    }

    /// <summary>Who won each finished top-cut match, by round.</summary>
    public ILookup<int, (long MatchId, long Winner)> TopCutWinnersByRound() =>
        Matches
            .Where(row => row["stage"].GetString() == "TopCut" && row["is_completed"].GetInt64() != 0 &&
                row["winner_entry_id"].ValueKind == JsonValueKind.Number)
            .ToLookup(
                row => row["round_number"].GetInt32(),
                row => (row["id"].GetInt64(), row["winner_entry_id"].GetInt64()));

    private static async Task<List<Dictionary<string, JsonElement>>> ReadRowsAsync(
        SqliteConnection connection,
        SqliteTransaction? tx,
        string sql,
        long tournamentId,
        CancellationToken cancellationToken)
    {
        await using var command = new SqliteCommand(sql, connection, tx);
        command.Parameters.AddWithValue("@tournamentId", tournamentId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        var rows = new List<Dictionary<string, JsonElement>>();
        while (await reader.ReadAsync(cancellationToken))
        {
            var row = new Dictionary<string, JsonElement>();
            for (var i = 0; i < reader.FieldCount; i++)
            {
                row[reader.GetName(i)] = JsonSerializer.SerializeToElement(reader.IsDBNull(i) ? null : reader.GetValue(i));
            }

            rows.Add(row);
        }

        return rows;
    }

    private static async Task WriteRowsAsync(
        SqliteConnection connection,
        SqliteTransaction tx,
        string table,
        string key,
        IEnumerable<Dictionary<string, JsonElement>> rows,
        CancellationToken cancellationToken)
    {
        // Column names come from this database, never from a client.
        foreach (var row in rows)
        {
            var columns = row.Keys.ToList();
            var updates = columns.Where(column => column != key).Select(column => $"{column} = excluded.{column}");
            await using var command = new SqliteCommand(
                $"""
                INSERT INTO {table} ({string.Join(", ", columns)})
                VALUES ({string.Join(", ", columns.Select((_, i) => $"@p{i}"))})
                ON CONFLICT ({key}) DO UPDATE SET {string.Join(", ", updates)};
                """,
                connection,
                tx);
            for (var i = 0; i < columns.Count; i++)
            {
                command.Parameters.AddWithValue($"@p{i}", ToDatabaseValue(row[columns[i]]));
            }

            await command.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    private static object ToDatabaseValue(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Null => DBNull.Value,
        JsonValueKind.Number when value.TryGetInt64(out var number) => number,
        JsonValueKind.Number => value.GetDouble(),
        _ => value.GetString()!
    };
}
