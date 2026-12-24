using BeybladeTournamentServer.TournamentLogic;
using Microsoft.Data.Sqlite;

namespace BeybladeTournamentServer.Services;

/// <summary>
/// Persists planned matches and applies automatic byes on the same connection/transaction.
///
/// Every bye is written as a completed match: <c>player2</c> null, winner = recipient.
/// Score recording is rejected for these rows, and <see cref="PlayerStatistics"/> counts them
/// as a win and a bye.
/// </summary>
internal static class MatchWriter
{
    public static async Task InsertPlannedMatchesAsync(
        SqliteConnection connection,
        SqliteTransaction tx,
        long tournamentId,
        IReadOnlyList<PlannedMatch> plannedMatches,
        CancellationToken cancellationToken)
    {
        var utcNowIso = DateTimeOffset.UtcNow.ToString("o");

        foreach (var plannedMatch in plannedMatches)
        {
            long? player2EntryId = plannedMatch.Player2EntryId;
            long? winnerEntryId = null;
            var isCompleted = false;
            string? completedAt = null;

            if (plannedMatch.IsBye)
            {
                player2EntryId = null;
                winnerEntryId = plannedMatch.Player1EntryId;
                isCompleted = true;
                completedAt = utcNowIso;
            }

            await using var matchInsertCmd = new SqliteCommand(
                """
          INSERT INTO matches (
              tournament_id, stage, round_number, bracket_slot,
              player1_entry_id, player2_entry_id, winner_entry_id,
              player1_points, player2_points, is_completed, completed_at
          ) VALUES (
              @tournamentId, @stage, @roundNumber, @bracketSlot,
              @player1EntryId, @player2EntryId, @winnerEntryId,
              @player1Points, @player2Points, @isCompleted, @completedAt
          );
          """,
                connection,
                tx);

            matchInsertCmd.Parameters.AddWithValue("@tournamentId", tournamentId);
            matchInsertCmd.Parameters.AddWithValue("@stage", plannedMatch.Stage);
            matchInsertCmd.Parameters.AddWithValue("@roundNumber", plannedMatch.RoundNumber);
            matchInsertCmd.Parameters.AddWithValue("@bracketSlot", plannedMatch.BracketSlot);
            matchInsertCmd.Parameters.AddWithValue("@player1EntryId", plannedMatch.Player1EntryId);
            matchInsertCmd.Parameters.AddWithValue(
                "@player2EntryId",
                (object?)player2EntryId ?? DBNull.Value);
            matchInsertCmd.Parameters.AddWithValue(
                "@winnerEntryId",
                (object?)winnerEntryId ?? DBNull.Value);
            matchInsertCmd.Parameters.AddWithValue("@player1Points", 0);
            matchInsertCmd.Parameters.AddWithValue("@player2Points", 0);
            matchInsertCmd.Parameters.AddWithValue("@isCompleted", isCompleted ? 1 : 0);
            matchInsertCmd.Parameters.AddWithValue(
                "@completedAt",
                (object?)completedAt ?? DBNull.Value);

            await matchInsertCmd.ExecuteNonQueryAsync(cancellationToken);
        }

        if (plannedMatches.Any(match => match.IsBye))
        {
            await PlayerStatistics.RecalculateAsync(connection, tx, tournamentId, cancellationToken);
        }
    }

    /// <summary>
    /// Turn an unfinished live match into a bye for <paramref name="recipientEntryId"/>.
    /// Used when the opponent drops.
    /// </summary>
    public static async Task CompleteMatchAsByeAsync(
        SqliteConnection connection,
        SqliteTransaction tx,
        long tournamentId,
        long matchId,
        long recipientEntryId,
        CancellationToken cancellationToken)
    {
        var utcNowIso = DateTimeOffset.UtcNow.ToString("o");

        await using var matchCmd = new SqliteCommand(
            """
        UPDATE matches
        SET player1_entry_id = @winnerEntryId,
            player2_entry_id = NULL,
            winner_entry_id = @winnerEntryId,
            player1_points = 0,
            player2_points = 0,
            player1_three_point_finishes = 0,
            player1_two_point_finishes = 0,
            player1_one_point_finishes = 0,
            player2_three_point_finishes = 0,
            player2_two_point_finishes = 0,
            player2_one_point_finishes = 0,
            is_completed = 1,
            completed_at = @completedAt
        WHERE id = @matchId AND tournament_id = @tournamentId;
        """,
            connection,
            tx);
        matchCmd.Parameters.AddWithValue("@winnerEntryId", recipientEntryId);
        matchCmd.Parameters.AddWithValue("@completedAt", utcNowIso);
        matchCmd.Parameters.AddWithValue("@matchId", matchId);
        matchCmd.Parameters.AddWithValue("@tournamentId", tournamentId);
        await matchCmd.ExecuteNonQueryAsync(cancellationToken);
        await PlayerStatistics.RecalculateAsync(connection, tx, tournamentId, cancellationToken);
    }

    public static async Task VoidMatchAsync(
        SqliteConnection connection,
        SqliteTransaction tx,
        long matchId,
        CancellationToken cancellationToken)
    {
        var utcNowIso = DateTimeOffset.UtcNow.ToString("o");

        await using var voidCmd = new SqliteCommand(
            """
        UPDATE matches
        SET is_completed = 1,
            completed_at = @completedAt,
            winner_entry_id = NULL,
            player2_entry_id = NULL
        WHERE id = @matchId;
        """,
            connection,
            tx);
        voidCmd.Parameters.AddWithValue("@completedAt", utcNowIso);
        voidCmd.Parameters.AddWithValue("@matchId", matchId);
        await voidCmd.ExecuteNonQueryAsync(cancellationToken);
    }
}
