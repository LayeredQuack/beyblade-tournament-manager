using BeybladeTournamentServer.SocketMessage;
using BeybladeTournamentServer.TournamentLogic;
using Microsoft.Data.Sqlite;

namespace BeybladeTournamentServer.Services;

/// <summary>Reads and writes the parts of a tournament that change when it moves between rounds.</summary>
internal static class ProgressionStore
{
    public static async Task<ProgressionState> LoadAsync(
        SqliteConnection connection,
        SqliteTransaction tx,
        long tournamentId,
        CancellationToken cancellationToken)
    {
        await using var command = new SqliteCommand(
            """
            SELECT status, swiss_rounds_total, current_round, top_cut_size, include_third_place_match
            FROM tournaments
            WHERE id = @tournamentId;
            """,
            connection,
            tx);
        command.Parameters.AddWithValue("@tournamentId", tournamentId);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            throw new KeyNotFoundException($"Tournament with ID {tournamentId} not found.");
        }

        return new ProgressionState(
            Status: reader.GetString(0),
            SwissRoundsTotal: reader.GetInt32(1),
            CurrentRound: reader.GetInt32(2),
            TopCutSize: reader.GetInt32(3),
            IncludeThirdPlaceMatch: reader.GetBoolean(4),
            PlayersInStandingsOrder: await LoadPlayersAsync(connection, tx, tournamentId, cancellationToken),
            Matches: await LoadMatchesAsync(connection, tx, tournamentId, cancellationToken));
    }

    public static async Task StartRoundAsync(
        SqliteConnection connection,
        SqliteTransaction tx,
        long tournamentId,
        ProgressionStep.StartRound round,
        CancellationToken cancellationToken)
    {
        foreach (var entryId in round.EliminatedEntryIds)
        {
            await ExecuteAsync(
                connection,
                tx,
                "UPDATE tournament_entries SET is_eliminated = 1 WHERE id = @entryId;",
                cancellationToken,
                ("@entryId", entryId));
        }

        await MatchWriter.InsertPlannedMatchesAsync(connection, tx, tournamentId, round.Matches, cancellationToken);
        await MoveToAsync(connection, tx, tournamentId, round.Status, round.RoundNumber, cancellationToken);
    }

    public static Task MoveToAsync(
        SqliteConnection connection,
        SqliteTransaction tx,
        long tournamentId,
        string status,
        int roundNumber,
        CancellationToken cancellationToken) =>
        ExecuteAsync(
            connection,
            tx,
            "UPDATE tournaments SET status = @status, current_round = @roundNumber WHERE id = @tournamentId;",
            cancellationToken,
            ("@status", status),
            ("@roundNumber", roundNumber),
            ("@tournamentId", tournamentId));

    public static Task FinishAsync(
        SqliteConnection connection,
        SqliteTransaction tx,
        long tournamentId,
        CancellationToken cancellationToken) =>
        ExecuteAsync(
            connection,
            tx,
            "UPDATE tournaments SET status = @status, completed_at = @completedAt WHERE id = @tournamentId;",
            cancellationToken,
            ("@status", TournamentStatusValues.Completed),
            ("@completedAt", DateTimeOffset.UtcNow.ToString("o")),
            ("@tournamentId", tournamentId));

    /// <summary>Deletes the knockout rounds after <paramref name="roundNumber"/> and reopens the event.</summary>
    public static Task<int> RemoveKnockoutRoundsAfterAsync(
        SqliteConnection connection,
        SqliteTransaction tx,
        long tournamentId,
        int roundNumber,
        CancellationToken cancellationToken) =>
        ExecuteAsync(
            connection,
            tx,
            """
            UPDATE tournaments SET completed_at = NULL WHERE id = @tournamentId;

            DELETE FROM matches
            WHERE tournament_id = @tournamentId AND stage <> @swiss AND round_number > @roundNumber;
            """,
            cancellationToken,
            ("@tournamentId", tournamentId),
            ("@swiss", MatchStageValues.Swiss),
            ("@roundNumber", roundNumber));

    /// <summary>Lets everyone who has not dropped back in, as they were before the top cut was made.</summary>
    public static Task ClearEliminationsAsync(
        SqliteConnection connection,
        SqliteTransaction tx,
        long tournamentId,
        CancellationToken cancellationToken) =>
        ExecuteAsync(
            connection,
            tx,
            "UPDATE tournament_entries SET is_eliminated = 0 WHERE tournament_id = @tournamentId AND is_dropped = 0;",
            cancellationToken,
            ("@tournamentId", tournamentId));

    private static async Task<List<TournamentPlayerState>> LoadPlayersAsync(
        SqliteConnection connection,
        SqliteTransaction tx,
        long tournamentId,
        CancellationToken cancellationToken)
    {
        await using var command = new SqliteCommand(
            $"""
            SELECT id, seed, wins, losses, byes, points_given, points_received, is_eliminated, is_dropped
            FROM tournament_entries
            WHERE tournament_id = @tournamentId
            ORDER BY {TournamentStandingsOrder.Sql};
            """,
            connection,
            tx);
        command.Parameters.AddWithValue("@tournamentId", tournamentId);

        var players = new List<TournamentPlayerState>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            players.Add(new TournamentPlayerState(
                EntryId: reader.GetInt64(0),
                Seed: reader.GetInt32(1),
                Wins: reader.GetInt32(2),
                Losses: reader.GetInt32(3),
                Byes: reader.GetInt32(4),
                PointsGiven: reader.GetInt32(5),
                PointsReceived: reader.GetInt32(6),
                IsEliminated: reader.GetBoolean(7),
                IsDropped: reader.GetBoolean(8)));
        }

        return players;
    }

    private static async Task<List<RecordedMatch>> LoadMatchesAsync(
        SqliteConnection connection,
        SqliteTransaction tx,
        long tournamentId,
        CancellationToken cancellationToken)
    {
        await using var command = new SqliteCommand(
            """
            SELECT stage, round_number, bracket_slot, player1_entry_id, player2_entry_id, winner_entry_id, is_completed
            FROM matches
            WHERE tournament_id = @tournamentId;
            """,
            connection,
            tx);
        command.Parameters.AddWithValue("@tournamentId", tournamentId);

        var matches = new List<RecordedMatch>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            matches.Add(new RecordedMatch(
                Stage: reader.GetString(0),
                RoundNumber: reader.GetInt32(1),
                BracketSlot: reader.GetInt32(2),
                Player1EntryId: reader.GetInt64(3),
                Player2EntryId: reader.IsDBNull(4) ? null : reader.GetInt64(4),
                WinnerEntryId: reader.IsDBNull(5) ? null : reader.GetInt64(5),
                IsCompleted: reader.GetBoolean(6)));
        }

        return matches;
    }

    private static async Task<int> ExecuteAsync(
        SqliteConnection connection,
        SqliteTransaction tx,
        string sql,
        CancellationToken cancellationToken,
        params (string Name, object Value)[] parameters)
    {
        await using var command = new SqliteCommand(sql, connection, tx);
        foreach (var (name, value) in parameters) command.Parameters.AddWithValue(name, value);
        return await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
