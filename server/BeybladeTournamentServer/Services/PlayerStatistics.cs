using Microsoft.Data.Sqlite;

namespace BeybladeTournamentServer.Services;

/// <summary>
/// Works out wins, losses, byes, points and finishes from the saved matches. The totals on
/// <c>tournament_entries</c> and <c>player_lifetime_stats</c> are only a stored copy of this
/// answer: call <see cref="RecalculateAsync"/> after changing matches and never adjust them by hand.
///
/// A completed match with a winner counts for both sides. A bye (no second player) counts as a
/// win and a bye. A voided match has no winner and counts for nobody.
/// </summary>
internal static class PlayerStatistics
{
    /// <summary>One row per player per finished match, from that player's point of view.</summary>
    private const string SidesSql = """
        sides AS (
            SELECT
                tournament_id,
                player1_entry_id AS entry_id,
                player1_played_by AS played_by,
                winner_entry_id = player1_entry_id AS won,
                player2_entry_id IS NULL AS is_bye,
                player1_points AS given,
                player2_points AS received,
                player1_three_point_finishes AS three,
                player1_two_point_finishes AS two,
                player1_one_point_finishes AS one,
                player2_three_point_finishes AS three_lost,
                player2_two_point_finishes AS two_lost,
                player2_one_point_finishes AS one_lost
            FROM matches
            WHERE is_completed = 1 AND winner_entry_id IS NOT NULL
            UNION ALL
            SELECT
                tournament_id,
                player2_entry_id,
                player2_played_by,
                winner_entry_id = player2_entry_id,
                0,
                player2_points,
                player1_points,
                player2_three_point_finishes,
                player2_two_point_finishes,
                player2_one_point_finishes,
                player1_three_point_finishes,
                player1_two_point_finishes,
                player1_one_point_finishes
            FROM matches
            WHERE is_completed = 1 AND winner_entry_id IS NOT NULL AND player2_entry_id IS NOT NULL
        )
        """;

    private const string EntryTotalsSql = $"""
        WITH {SidesSql}
        UPDATE tournament_entries
        SET (wins, losses, byes, points_given, points_received,
             three_point_finishes, two_point_finishes, one_point_finishes) = (
            SELECT
                COALESCE(SUM(won), 0),
                COALESCE(SUM(NOT won), 0),
                COALESCE(SUM(is_bye), 0),
                COALESCE(SUM(given), 0),
                COALESCE(SUM(received), 0),
                COALESCE(SUM(three), 0),
                COALESCE(SUM(two), 0),
                COALESCE(SUM(one), 0)
            FROM sides
            WHERE sides.tournament_id = @tournamentId AND sides.entry_id = tournament_entries.id
        )
        WHERE tournament_id = @tournamentId;
        """;

    /// <summary>
    /// Career totals of everyone who has played in this tournament, over all their tournaments.
    /// Without a tournament: of every player. A match belongs to whoever played it, even if their roster slot was later given to a substitute.
    /// </summary>
    private const string LifetimeTotalsSql = $"""
        WITH {SidesSql},
        participants AS (
            SELECT player_id FROM tournament_entries WHERE tournament_id = @tournamentId
            UNION
            SELECT player1_played_by FROM matches
            WHERE tournament_id = @tournamentId AND player1_played_by IS NOT NULL
            UNION
            SELECT player2_played_by FROM matches
            WHERE tournament_id = @tournamentId AND player2_played_by IS NOT NULL
            UNION
            SELECT id FROM players WHERE @tournamentId IS NULL
        ),
        totals AS (
            SELECT
                COALESCE(s.played_by, e.player_id) AS player_id,
                SUM(won) AS wins,
                SUM(NOT won) AS losses,
                SUM(is_bye) AS byes,
                SUM(given) AS given,
                SUM(received) AS received,
                SUM(three) AS three,
                SUM(two) AS two,
                SUM(one) AS one,
                SUM(three_lost) AS three_lost,
                SUM(two_lost) AS two_lost,
                SUM(one_lost) AS one_lost
            FROM sides s
            JOIN tournament_entries e ON e.id = s.entry_id
            GROUP BY COALESCE(s.played_by, e.player_id)
        )
        INSERT INTO player_lifetime_stats (
            player_id, wins, losses, byes, points_given, points_received,
            three_point_finishes, two_point_finishes, one_point_finishes,
            three_point_lost, two_point_lost, one_point_lost)
        SELECT
            p.player_id,
            COALESCE(t.wins, 0), COALESCE(t.losses, 0), COALESCE(t.byes, 0),
            COALESCE(t.given, 0), COALESCE(t.received, 0),
            COALESCE(t.three, 0), COALESCE(t.two, 0), COALESCE(t.one, 0),
            COALESCE(t.three_lost, 0), COALESCE(t.two_lost, 0), COALESCE(t.one_lost, 0)
        FROM participants p
        LEFT JOIN totals t ON t.player_id = p.player_id
        WHERE TRUE
        ON CONFLICT (player_id) DO UPDATE SET
            wins = excluded.wins,
            losses = excluded.losses,
            byes = excluded.byes,
            points_given = excluded.points_given,
            points_received = excluded.points_received,
            three_point_finishes = excluded.three_point_finishes,
            two_point_finishes = excluded.two_point_finishes,
            one_point_finishes = excluded.one_point_finishes,
            three_point_lost = excluded.three_point_lost,
            two_point_lost = excluded.two_point_lost,
            one_point_lost = excluded.one_point_lost;
        """;

    public static async Task RecalculateAsync(
        SqliteConnection connection,
        SqliteTransaction tx,
        long tournamentId,
        CancellationToken cancellationToken)
    {
        await using var command = new SqliteCommand(EntryTotalsSql + LifetimeTotalsSql, connection, tx);
        command.Parameters.AddWithValue("@tournamentId", tournamentId);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>
    /// Career totals of every player. Needed after an undo, which can remove someone from a
    /// tournament; their matches there no longer count.
    /// </summary>
    public static async Task RecalculateCareersAsync(
        SqliteConnection connection,
        SqliteTransaction tx,
        CancellationToken cancellationToken)
    {
        await using var command = new SqliteCommand(LifetimeTotalsSql, connection, tx);
        command.Parameters.AddWithValue("@tournamentId", DBNull.Value);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>
    /// Call before a roster slot changes hands, so that finished matches stay on the record of
    /// the player who played them. (Without a name on it, a match belongs to the slot's current player.)
    /// </summary>
    public static async Task KeepFinishedMatchesWithAsync(
        SqliteConnection connection,
        SqliteTransaction tx,
        long entryId,
        long playerId,
        CancellationToken cancellationToken)
    {
        await using var command = new SqliteCommand(
            """
            UPDATE matches SET player1_played_by = @playerId
            WHERE player1_entry_id = @entryId AND is_completed = 1 AND player1_played_by IS NULL;
            UPDATE matches SET player2_played_by = @playerId
            WHERE player2_entry_id = @entryId AND is_completed = 1 AND player2_played_by IS NULL;
            """,
            connection,
            tx);
        command.Parameters.AddWithValue("@playerId", playerId);
        command.Parameters.AddWithValue("@entryId", entryId);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
