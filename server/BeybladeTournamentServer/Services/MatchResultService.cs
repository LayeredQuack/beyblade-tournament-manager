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
      int oldP1Points;
      int oldP2Points;
      int oldP1Three;
      int oldP1Two;
      int oldP1One;
      int oldP2Three;
      int oldP2Two;
      int oldP2One;

      await using (var selectMatchCmd = new SqliteCommand(
          """
                SELECT
                    player1_entry_id,
                    player2_entry_id,
                    stage,
                    round_number,
                    is_completed,
                    winner_entry_id,
                    COALESCE(player1_points, 0),
                    COALESCE(player2_points, 0),
                    COALESCE(player1_three_point_finishes, 0),
                    COALESCE(player1_two_point_finishes, 0),
                    COALESCE(player1_one_point_finishes, 0),
                    COALESCE(player2_three_point_finishes, 0),
                    COALESCE(player2_two_point_finishes, 0),
                    COALESCE(player2_one_point_finishes, 0)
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
        oldP1Points = reader.GetInt32(6);
        oldP2Points = reader.GetInt32(7);
        oldP1Three = reader.GetInt32(8);
        oldP1Two = reader.GetInt32(9);
        oldP1One = reader.GetInt32(10);
        oldP2Three = reader.GetInt32(11);
        oldP2Two = reader.GetInt32(12);
        oldP2One = reader.GetInt32(13);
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

      long p1PlayerId;
      long p2PlayerId;
      await using (var playerIdsCmd = new SqliteCommand(
          """
                SELECT id, player_id
                FROM tournament_entries
                WHERE tournament_id = @tournamentId AND id IN (@p1EntryId, @p2EntryId);
                """,
          connection,
          tx))
      {
        playerIdsCmd.Parameters.AddWithValue("@tournamentId", request.TournamentId);
        playerIdsCmd.Parameters.AddWithValue("@p1EntryId", player1EntryId);
        playerIdsCmd.Parameters.AddWithValue("@p2EntryId", p2Id);

        long? foundP1 = null;
        long? foundP2 = null;
        await using var reader = await playerIdsCmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
          var entryId = reader.GetInt64(0);
          var playerId = reader.GetInt64(1);
          if (entryId == player1EntryId) foundP1 = playerId;
          if (entryId == p2Id) foundP2 = playerId;
        }

        if (!foundP1.HasValue || !foundP2.HasValue)
        {
          throw new KeyNotFoundException("Could not resolve player IDs for match entries.");
        }

        p1PlayerId = foundP1.Value;
        p2PlayerId = foundP2.Value;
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

      var currentP1 = new MatchSideResult(
          request.Player1Points,
          new MatchFinishCounts(
              request.Player1ThreePointFinishes,
              request.Player1TwoPointFinishes,
              request.Player1OnePointFinishes));
      var currentP2 = new MatchSideResult(
          request.Player2Points,
          new MatchFinishCounts(
              request.Player2ThreePointFinishes,
              request.Player2TwoPointFinishes,
              request.Player2OnePointFinishes));
      var previousP1 = new MatchSideResult(
          oldP1Points,
          new MatchFinishCounts(oldP1Three, oldP1Two, oldP1One));
      var previousP2 = new MatchSideResult(
          oldP2Points,
          new MatchFinishCounts(oldP2Three, oldP2Two, oldP2One));

      var p1Delta = MatchStatisticsDeltaCalculator.Calculate(
          current: currentP1,
          currentOpponent: currentP2,
          previous: previousP1,
          previousOpponent: previousP2,
          wasCompleted: wasCompleted,
          isWinner: p1Won,
          wasWinner: oldWinnerEntryId == player1EntryId,
          wasLoser: oldWinnerEntryId == p2Id,
          eliminate: !p1Won && isKnockout);
      var p2Delta = MatchStatisticsDeltaCalculator.Calculate(
          current: currentP2,
          currentOpponent: currentP1,
          previous: previousP2,
          previousOpponent: previousP1,
          wasCompleted: wasCompleted,
          isWinner: !p1Won,
          wasWinner: oldWinnerEntryId == p2Id,
          wasLoser: oldWinnerEntryId == player1EntryId,
          eliminate: p1Won && isKnockout);

      await ApplyEntryStatsDeltaAsync(
          connection, tx, player1EntryId, request.TournamentId, p1Delta, cancellationToken);
      await ApplyEntryStatsDeltaAsync(
          connection, tx, p2Id, request.TournamentId, p2Delta, cancellationToken);

      if (string.Equals(stage, MatchStageValues.TopCut, StringComparison.OrdinalIgnoreCase))
      {
        await SynchronizeKnockoutEliminationAsync(
            connection, tx, request.TournamentId, player1EntryId, p2Id, cancellationToken);
      }

      await using (var ensureLifetimeRowsCmd = new SqliteCommand(
          """
                INSERT OR IGNORE INTO player_lifetime_stats (player_id)
                VALUES (@p1PlayerId), (@p2PlayerId);
                """,
          connection,
          tx))
      {
        ensureLifetimeRowsCmd.Parameters.AddWithValue("@p1PlayerId", p1PlayerId);
        ensureLifetimeRowsCmd.Parameters.AddWithValue("@p2PlayerId", p2PlayerId);
        await ensureLifetimeRowsCmd.ExecuteNonQueryAsync(cancellationToken);
      }

      await ApplyLifetimeStatsDeltaAsync(connection, tx, p1PlayerId, p1Delta, cancellationToken);
      await ApplyLifetimeStatsDeltaAsync(connection, tx, p2PlayerId, p2Delta, cancellationToken);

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

  private static async Task ApplyEntryStatsDeltaAsync(
      SqliteConnection connection,
      SqliteTransaction tx,
      long entryId,
      long tournamentId,
      MatchStatisticsDelta delta,
      CancellationToken cancellationToken)
  {
    await using var cmd = new SqliteCommand(
        """
        UPDATE tournament_entries
        SET wins = wins + @wins,
            losses = losses + @losses,
            points_given = points_given + @pointsGiven,
            points_received = points_received + @pointsReceived,
            three_point_finishes = three_point_finishes + @threeFinishes,
            two_point_finishes = two_point_finishes + @twoFinishes,
            one_point_finishes = one_point_finishes + @oneFinishes,
            is_eliminated = CASE WHEN @eliminate = 1 THEN 1 ELSE is_eliminated END
        WHERE id = @entryId AND tournament_id = @tournamentId;
        """,
        connection,
        tx);
    AddStatisticsDeltaParameters(cmd, delta);
    cmd.Parameters.AddWithValue("@eliminate", delta.Eliminate ? 1 : 0);
    cmd.Parameters.AddWithValue("@entryId", entryId);
    cmd.Parameters.AddWithValue("@tournamentId", tournamentId);
    await cmd.ExecuteNonQueryAsync(cancellationToken);
  }

  private static async Task ApplyLifetimeStatsDeltaAsync(
      SqliteConnection connection,
      SqliteTransaction tx,
      long playerId,
      MatchStatisticsDelta delta,
      CancellationToken cancellationToken)
  {
    await using var cmd = new SqliteCommand(
        """
        UPDATE player_lifetime_stats
        SET wins = wins + @wins,
            losses = losses + @losses,
            points_given = points_given + @pointsGiven,
            points_received = points_received + @pointsReceived,
            three_point_finishes = three_point_finishes + @threeFinishes,
            two_point_finishes = two_point_finishes + @twoFinishes,
            one_point_finishes = one_point_finishes + @oneFinishes,
            three_point_lost = three_point_lost + @threeLost,
            two_point_lost = two_point_lost + @twoLost,
            one_point_lost = one_point_lost + @oneLost
        WHERE player_id = @playerId;
        """,
        connection,
        tx);
    AddStatisticsDeltaParameters(cmd, delta);
    cmd.Parameters.AddWithValue("@threeLost", delta.FinishesLost.Three);
    cmd.Parameters.AddWithValue("@twoLost", delta.FinishesLost.Two);
    cmd.Parameters.AddWithValue("@oneLost", delta.FinishesLost.One);
    cmd.Parameters.AddWithValue("@playerId", playerId);
    await cmd.ExecuteNonQueryAsync(cancellationToken);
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

  private static void AddStatisticsDeltaParameters(
      SqliteCommand command,
      MatchStatisticsDelta delta)
  {
    command.Parameters.AddWithValue("@wins", delta.Wins);
    command.Parameters.AddWithValue("@losses", delta.Losses);
    command.Parameters.AddWithValue("@pointsGiven", delta.PointsGiven);
    command.Parameters.AddWithValue("@pointsReceived", delta.PointsReceived);
    command.Parameters.AddWithValue("@threeFinishes", delta.Finishes.Three);
    command.Parameters.AddWithValue("@twoFinishes", delta.Finishes.Two);
    command.Parameters.AddWithValue("@oneFinishes", delta.Finishes.One);
  }

}