using BeybladeTournamentServer.SocketMessage;
using Microsoft.Data.Sqlite;

namespace BeybladeTournamentServer.Services;

public sealed class MatchResultService
{
  private readonly TournamentDbAccess _db;
  private readonly TournamentQueryService _queryService;
  private readonly RoundProgressionService _roundProgression;
  private readonly ILogger<MatchResultService> _logger;

  public MatchResultService(
      TournamentDbAccess db,
      TournamentQueryService queryService,
      RoundProgressionService roundProgression,
      ILogger<MatchResultService> logger)
  {
    _db = db;
    _queryService = queryService;
    _roundProgression = roundProgression;
    _logger = logger;
  }

  public async Task<TournamentSnapshot> RecordMatchResultAsync(
      RecordMatchResultRequestPayload request,
      CancellationToken cancellationToken = default)
  {
    if (request.TournamentId <= 0)
    {
      throw new ArgumentException("Tournament ID must be a positive integer.");
    }

    if (request.MatchId <= 0)
    {
      throw new ArgumentException("Match ID must be a positive integer.");
    }

    if (request.Player1Points < 0 || request.Player2Points < 0)
    {
      throw new ArgumentException("Player points cannot be negative.");
    }

    if (request.Player1Points == request.Player2Points)
    {
      throw new ArgumentException("Match points cannot be tied.");
    }

    if (request.Player1ThreePointFinishes < 0 ||
        request.Player1TwoPointFinishes < 0 ||
        request.Player1OnePointFinishes < 0 ||
        request.Player2ThreePointFinishes < 0 ||
        request.Player2TwoPointFinishes < 0 ||
        request.Player2OnePointFinishes < 0)
    {
      throw new ArgumentException("Finish counts cannot be negative.");
    }

    var p1FinishTotal =
        request.Player1ThreePointFinishes * 3 +
        request.Player1TwoPointFinishes * 2 +
        request.Player1OnePointFinishes;

    if (p1FinishTotal > 0 && p1FinishTotal != request.Player1Points)
    {
      throw new ArgumentException(
          $"Player 1 finish points ({p1FinishTotal}) do not match Player 1 points ({request.Player1Points}).");
    }

    var p2FinishTotal =
        request.Player2ThreePointFinishes * 3 +
        request.Player2TwoPointFinishes * 2 +
        request.Player2OnePointFinishes;

    if (p2FinishTotal > 0 && p2FinishTotal != request.Player2Points)
    {
      throw new ArgumentException(
          $"Player 2 finish points ({p2FinishTotal}) do not match Player 2 points ({request.Player2Points}).");
    }

    await using var connection = await _db.OpenConnectionAsync(cancellationToken);
    await using var tx = await TournamentDbAccess.BeginTransactionAsync(connection, cancellationToken);

    try
    {
      long player1EntryId;
      long? player2EntryId;
      string stage;
      int roundNumber;
      bool wasCompleted;
      long? oldWinnerEntryId;

      await using (var selectMatchCmd = new SqliteCommand(
          """
                SELECT
                    player1_entry_id,
                    player2_entry_id,
                    stage,
                    round_number,
                    is_completed,
                    winner_entry_id
                FROM matches
                WHERE id = @matchId AND tournament_id = @tournamentId
                LIMIT 1;
                """,
          connection,
          tx))
      {
        selectMatchCmd.Parameters.AddWithValue("@matchId", request.MatchId);
        selectMatchCmd.Parameters.AddWithValue("@tournamentId", request.TournamentId);

        await using var reader = await selectMatchCmd.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
          throw new KeyNotFoundException(
              $"Match {request.MatchId} in tournament {request.TournamentId} not found.");
        }

        player1EntryId = reader.GetInt64(0);
        player2EntryId = reader.IsDBNull(1) ? (long?)null : reader.GetInt64(1);
        stage = reader.GetString(2);
        roundNumber = reader.GetInt32(3);
        wasCompleted = reader.GetInt32(4) != 0;
        oldWinnerEntryId = reader.IsDBNull(5) ? (long?)null : reader.GetInt64(5);
      }

      if (!player2EntryId.HasValue)
      {
        throw new InvalidOperationException("Cannot record a score result for a BYE match.");
      }

      var p2Id = player2EntryId.Value;
      var isKnockout = !string.Equals(stage, MatchStageValues.Swiss, StringComparison.OrdinalIgnoreCase);

      // Once a completed REST-linked round has entered the notification outbox, its
      // winner list is immutable from QuackStudio's point of view. Reject corrections
      // rather than leaving previously awarded currency inconsistent with this bracket.
      if (wasCompleted && isKnockout && await HasQueuedRestRoundWinnersAsync(
              connection, tx, request.TournamentId, roundNumber, cancellationToken))
      {
        throw new InvalidOperationException(
            "This result cannot be corrected because the round winner rewards have already been queued for QuackStudio.");
      }

      var p1Won = request.Player1Points > request.Player2Points;
      var winnerEntryId = p1Won ? player1EntryId : p2Id;
      var winnerChanges = wasCompleted && oldWinnerEntryId != winnerEntryId;

      // Fixing only the score never affects who advanced. Changing the winner does, so the
      // rounds generated from it are rebuilt, which is safe only until one has been played.
      if (winnerChanges && isKnockout)
      {
        if (await HasDroppedParticipantAsync(
                connection, tx, request.TournamentId, player1EntryId, p2Id, cancellationToken))
        {
          throw new InvalidOperationException(
              "This knockout winner cannot be changed because one of its participants has since dropped from the tournament.");
        }

        if (string.Equals(stage, MatchStageValues.TopCut, StringComparison.OrdinalIgnoreCase) &&
            !await _roundProgression.TryRewindKnockoutAsync(
                connection, tx, request.TournamentId, roundNumber, cancellationToken))
        {
          throw new InvalidOperationException(
              "This knockout winner cannot be changed because a match in a later round has already been played.");
        }
      }

      // Correcting a Swiss score can change who made the top cut. Re-seed it if nobody has
      // played a top-cut match yet; afterwards only the statistics are corrected.
      if (wasCompleted && !isKnockout && await IsTournamentPastSwissAsync(
              connection, tx, request.TournamentId, cancellationToken))
      {
        await _roundProgression.TryRewindKnockoutAsync(
            connection, tx, request.TournamentId, roundNumber: 0, cancellationToken);
      }

      var completedAt = DateTimeOffset.UtcNow.ToString("o");

      await using (var updateMatchCmd = new SqliteCommand(
          """
                UPDATE matches
                SET player1_points = @p1Points,
                    player2_points = @p2Points,
                    player1_three_point_finishes = @p1Three,
                    player1_two_point_finishes = @p1Two,
                    player1_one_point_finishes = @p1One,
                    player2_three_point_finishes = @p2Three,
                    player2_two_point_finishes = @p2Two,
                    player2_one_point_finishes = @p2One,
                    winner_entry_id = @winnerEntryId,
                    is_completed = 1,
                    completed_at = @completedAt
                WHERE id = @matchId AND tournament_id = @tournamentId;
                """,
          connection,
          tx))
      {
        updateMatchCmd.Parameters.AddWithValue("@p1Points", request.Player1Points);
        updateMatchCmd.Parameters.AddWithValue("@p2Points", request.Player2Points);
        updateMatchCmd.Parameters.AddWithValue("@p1Three", request.Player1ThreePointFinishes);
        updateMatchCmd.Parameters.AddWithValue("@p1Two", request.Player1TwoPointFinishes);
        updateMatchCmd.Parameters.AddWithValue("@p1One", request.Player1OnePointFinishes);
        updateMatchCmd.Parameters.AddWithValue("@p2Three", request.Player2ThreePointFinishes);
        updateMatchCmd.Parameters.AddWithValue("@p2Two", request.Player2TwoPointFinishes);
        updateMatchCmd.Parameters.AddWithValue("@p2One", request.Player2OnePointFinishes);
        updateMatchCmd.Parameters.AddWithValue("@winnerEntryId", winnerEntryId);
        updateMatchCmd.Parameters.AddWithValue("@completedAt", completedAt);
        updateMatchCmd.Parameters.AddWithValue("@matchId", request.MatchId);
        updateMatchCmd.Parameters.AddWithValue("@tournamentId", request.TournamentId);
        await updateMatchCmd.ExecuteNonQueryAsync(cancellationToken);
      }

      await PlayerStatistics.RecalculateAsync(connection, tx, request.TournamentId, cancellationToken);

      if (string.Equals(stage, MatchStageValues.TopCut, StringComparison.OrdinalIgnoreCase))
      {
        await SynchronizeKnockoutEliminationAsync(
            connection, tx, request.TournamentId, player1EntryId, p2Id, cancellationToken);
      }

      await _roundProgression.TryAdvanceIfRoundCompleteAsync(
          connection,
          tx,
          request.TournamentId,
          cancellationToken);

      await tx.CommitAsync(cancellationToken);

      _logger.LogInformation(
          "Recorded match {MatchId} result for tournament {TournamentId}: {P1}-{P2}, winner entry {WinnerEntryId}.",
          request.MatchId,
          request.TournamentId,
          request.Player1Points,
          request.Player2Points,
          winnerEntryId);
    }
    catch
    {
      await tx.RollbackAsync(cancellationToken);
      throw;
    }

    var snapshot = await _queryService.GetTournamentAsync(request.TournamentId, cancellationToken);
    return snapshot ?? throw new KeyNotFoundException($"Tournament with ID {request.TournamentId} not found.");
  }

  private static async Task<bool> HasQueuedRestRoundWinnersAsync(
      SqliteConnection connection,
      SqliteTransaction tx,
      long tournamentId,
      int roundNumber,
      CancellationToken cancellationToken)
  {
    await using var command = new SqliteCommand(
        "SELECT EXISTS (SELECT 1 FROM rest_notification_outbox WHERE event_key = @eventKey);",
        connection,
        tx);
    command.Parameters.AddWithValue("@eventKey", $"round-winners:{tournamentId}:{roundNumber}");
    return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken)) != 0;
  }

  private static async Task<bool> IsTournamentPastSwissAsync(
      SqliteConnection connection,
      SqliteTransaction tx,
      long tournamentId,
      CancellationToken cancellationToken)
  {
    await using var command = new SqliteCommand(
        """
        SELECT EXISTS (
            SELECT 1 FROM matches
            WHERE tournament_id = @tournamentId AND stage <> @swiss
        );
        """,
        connection,
        tx);
    command.Parameters.AddWithValue("@tournamentId", tournamentId);
    command.Parameters.AddWithValue("@swiss", MatchStageValues.Swiss);
    return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken)) != 0;
  }

  private static async Task<bool> HasDroppedParticipantAsync(
      SqliteConnection connection,
      SqliteTransaction tx,
      long tournamentId,
      long player1EntryId,
      long player2EntryId,
      CancellationToken cancellationToken)
  {
    await using var command = new SqliteCommand(
        """
        SELECT EXISTS (
            SELECT 1
            FROM tournament_entries
            WHERE tournament_id = @tournamentId
              AND id IN (@player1EntryId, @player2EntryId)
              AND is_dropped = 1
        );
        """,
        connection,
        tx);
    command.Parameters.AddWithValue("@tournamentId", tournamentId);
    command.Parameters.AddWithValue("@player1EntryId", player1EntryId);
    command.Parameters.AddWithValue("@player2EntryId", player2EntryId);
    return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken)) != 0;
  }

  /// <summary>
  /// A knockout player is out once they have lost any top-cut match. Checking every match, not just
  /// the one being saved, keeps a later loss in place when an earlier score is corrected.
  /// </summary>
  private static async Task SynchronizeKnockoutEliminationAsync(
      SqliteConnection connection,
      SqliteTransaction tx,
      long tournamentId,
      long player1EntryId,
      long player2EntryId,
      CancellationToken cancellationToken)
  {
    await using var command = new SqliteCommand(
        """
        UPDATE tournament_entries
        SET is_eliminated = is_dropped = 1 OR EXISTS (
            SELECT 1 FROM matches
            WHERE tournament_id = @tournamentId
              AND stage = @topCut
              AND is_completed = 1
              AND winner_entry_id <> tournament_entries.id
              AND tournament_entries.id IN (matches.player1_entry_id, matches.player2_entry_id)
        )
        WHERE tournament_id = @tournamentId
          AND id IN (@player1EntryId, @player2EntryId);
        """,
        connection,
        tx);
    command.Parameters.AddWithValue("@topCut", MatchStageValues.TopCut);
    command.Parameters.AddWithValue("@tournamentId", tournamentId);
    command.Parameters.AddWithValue("@player1EntryId", player1EntryId);
    command.Parameters.AddWithValue("@player2EntryId", player2EntryId);
    await command.ExecuteNonQueryAsync(cancellationToken);
  }
}
