namespace BeybladeTournamentServer.Services;

/// <summary>Who won each completed tournament: the winner of the last top-cut round, or else the top of the standings.</summary>
internal static class TournamentChampion
{
    /// <summary>A common table expression <c>champions(tournament_id, entry_id)</c>.</summary>
    public const string CteSql = $"""
        champions AS (
            SELECT
                t.id AS tournament_id,
                COALESCE(
                    (
                        SELECT last_match.winner_entry_id
                        FROM matches last_match
                        WHERE last_match.tournament_id = t.id AND last_match.stage = 'TopCut' AND last_match.is_completed = 1
                        ORDER BY last_match.round_number DESC, last_match.bracket_slot
                        LIMIT 1
                    ),
                    (
                        SELECT id FROM tournament_entries
                        WHERE tournament_id = t.id
                        ORDER BY {TournamentStandingsOrder.Sql}
                        LIMIT 1
                    )
                ) AS entry_id
            FROM tournaments t
            WHERE t.status = 'Completed'
        )
        """;
}
