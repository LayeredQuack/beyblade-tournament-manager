using System.Globalization;
using BeybladeTournamentServer.SocketMessage;
using Microsoft.Data.Sqlite;

namespace BeybladeTournamentServer.Services;

/// <summary>A blader's public career page, worked out from their finished matches.</summary>
public sealed class BladerProfileService(TournamentDbAccess db, PlayerDirectoryService directory)
{
    private const int MaxCombos = 12;

    private sealed record PlayedMatch(
        long OpponentId, string OpponentName, string? OpponentPicture,
        bool Won, int Given, int Received, string Combos);

    public async Task<BladerProfileLoadedResponsePayload> GetAsync(long playerId, CancellationToken cancellationToken = default)
    {
        var player = await directory.FindAsync(playerId, cancellationToken)
            ?? throw new KeyNotFoundException("That blader does not exist.");

        await using var connection = await db.OpenConnectionAsync(cancellationToken);
        var matches = await LoadMatchesAsync(connection, playerId, cancellationToken);
        return new BladerProfileLoadedResponsePayload(
            player with { Player = player.Player with { ContactInfo = null } },
            await LoadFinishesAsync(connection, playerId, cancellationToken),
            SummarizeOpponents(matches),
            SummarizeCombos(matches),
            await LoadTournamentsAsync(connection, playerId, cancellationToken));
    }

    private static List<HeadToHeadRecord> SummarizeOpponents(IEnumerable<PlayedMatch> matches) =>
        matches
            .GroupBy(match => match.OpponentId)
            .Select(group => new HeadToHeadRecord(
                group.Key,
                group.First().OpponentName,
                group.First().OpponentPicture,
                group.Count(match => match.Won),
                group.Count(match => !match.Won),
                group.Sum(match => match.Given),
                group.Sum(match => match.Received)))
            .OrderByDescending(record => record.Wins + record.Losses)
            .ThenBy(record => record.OpponentName, StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>Each line of the combo note is one Beyblade. A blader may bring several to one match.</summary>
    private static List<ComboRecord> SummarizeCombos(IEnumerable<PlayedMatch> matches) =>
        matches
            .SelectMany(match => match.Combos
                .Split('\n')
                .Select(line => string.Join(' ', line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)))
                .Where(line => line.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(combo => (combo, match.Won)))
            .GroupBy(use => use.combo, StringComparer.OrdinalIgnoreCase)
            .Select(group => new ComboRecord(group.First().combo, group.Count(use => use.Won), group.Count(use => !use.Won)))
            .OrderByDescending(record => record.Wins + record.Losses)
            .ThenByDescending(record => record.Wins)
            .ThenBy(record => record.Combo, StringComparer.OrdinalIgnoreCase)
            .Take(MaxCombos)
            .ToList();

    private static async Task<List<PlayedMatch>> LoadMatchesAsync(
        SqliteConnection connection,
        long playerId,
        CancellationToken cancellationToken)
    {
        // Newest first, so the first spelling of a name or combo is the current one.
        await using var command = new SqliteCommand(
            """
            WITH played AS (
                SELECT m.*,
                       COALESCE(m.player1_played_by, e1.player_id) AS p1,
                       COALESCE(m.player2_played_by, e2.player_id) AS p2
                FROM matches m
                JOIN tournament_entries e1 ON e1.id = m.player1_entry_id
                JOIN tournament_entries e2 ON e2.id = m.player2_entry_id
                WHERE m.is_completed = 1 AND m.winner_entry_id IS NOT NULL
            )
            SELECT o.id, o.display_name, o.profile_picture_url,
                   winner_entry_id = CASE WHEN p1 = @playerId THEN player1_entry_id ELSE player2_entry_id END,
                   CASE WHEN p1 = @playerId THEN player1_points ELSE player2_points END,
                   CASE WHEN p1 = @playerId THEN player2_points ELSE player1_points END,
                   COALESCE(CASE WHEN p1 = @playerId THEN player1_beyblades ELSE player2_beyblades END, '')
            FROM played
            JOIN players o ON o.id = CASE WHEN p1 = @playerId THEN p2 ELSE p1 END
            WHERE p1 = @playerId OR p2 = @playerId
            ORDER BY played.id DESC;
            """,
            connection);
        command.Parameters.AddWithValue("@playerId", playerId);

        var matches = new List<PlayedMatch>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            matches.Add(new PlayedMatch(
                reader.GetInt64(0),
                reader.GetString(1),
                reader.IsDBNull(2) ? null : reader.GetString(2),
                reader.GetBoolean(3),
                reader.GetInt32(4),
                reader.GetInt32(5),
                reader.GetString(6)));
        }

        return matches;
    }

    private static async Task<FinishTotals> LoadFinishesAsync(
        SqliteConnection connection,
        long playerId,
        CancellationToken cancellationToken)
    {
        await using var command = new SqliteCommand(
            "SELECT three_point_finishes, two_point_finishes, one_point_finishes FROM player_lifetime_stats WHERE player_id = @playerId;",
            connection);
        command.Parameters.AddWithValue("@playerId", playerId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? new FinishTotals(reader.GetInt32(0), reader.GetInt32(1), reader.GetInt32(2))
            : new FinishTotals(0, 0, 0);
    }

    private static async Task<List<BladerTournamentResult>> LoadTournamentsAsync(
        SqliteConnection connection,
        long playerId,
        CancellationToken cancellationToken)
    {
        await using var command = new SqliteCommand(
            $"""
            WITH {TournamentChampion.CteSql},
            ranked AS (
                SELECT id, tournament_id, player_id, wins, losses,
                       ROW_NUMBER() OVER (PARTITION BY tournament_id ORDER BY {TournamentStandingsOrder.Sql}) AS placement,
                       COUNT(*) OVER (PARTITION BY tournament_id) AS player_count
                FROM tournament_entries
            )
            SELECT t.id, t.name, t.created_at, ranked.player_count,
                   CASE WHEN t.status = 'Completed' THEN ranked.placement END,
                   COALESCE(champions.entry_id = ranked.id, 0),
                   ranked.wins, ranked.losses
            FROM ranked
            JOIN tournaments t ON t.id = ranked.tournament_id
            LEFT JOIN champions ON champions.tournament_id = t.id
            WHERE ranked.player_id = @playerId
            ORDER BY t.id DESC;
            """,
            connection);
        command.Parameters.AddWithValue("@playerId", playerId);

        var results = new List<BladerTournamentResult>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            results.Add(new BladerTournamentResult(
                TournamentId: reader.GetInt64(0),
                TournamentName: reader.GetString(1),
                CreatedAt: DateTimeOffset.Parse(
                    reader.GetString(2), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal),
                PlayerCount: reader.GetInt32(3),
                Placement: reader.IsDBNull(4) ? null : reader.GetInt32(4),
                IsChampion: reader.GetBoolean(5),
                Wins: reader.GetInt32(6),
                Losses: reader.GetInt32(7)));
        }

        return results;
    }
}
