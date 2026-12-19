namespace BeybladeTournamentServer.Services;

/// <summary>Canonical SQL tie-break order for displayed standings and Top-Cut seeding.</summary>
internal static class TournamentStandingsOrder
{
    public const string Sql = """
        CASE WHEN is_dropped = 0 THEN 0 ELSE 1 END,
        CASE WHEN is_eliminated = 0 THEN 0 ELSE 1 END,
        wins DESC,
        three_point_finishes DESC,
        two_point_finishes DESC,
        one_point_finishes DESC,
        (points_given - points_received) DESC,
        points_given DESC,
        seed ASC
        """;
}
