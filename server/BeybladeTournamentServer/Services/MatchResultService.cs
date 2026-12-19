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
        wasCompleted = reader.GetInt32(3) != 0;
        oldWinnerEntryId = reader.IsDBNull(4) ? (long?)null : reader.GetInt64(4);
        oldP1Points = reader.GetInt32(5);
        oldP2Points = reader.GetInt32(6);
        oldP1Three = reader.GetInt32(7);
        oldP1Two = reader.GetInt32(8);
        oldP1One = reader.GetInt32(9);
        oldP2Three = reader.GetInt32(10);
        oldP2Two = reader.GetInt32(11);
        oldP2One = reader.GetInt32(12);
      }

      if (!player2EntryId.HasValue)
      {
        throw new InvalidOperationException("Cannot record a score result for a BYE match.");
      }

      var p2Id = player2EntryId.Value;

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

      var p1Won = request.Player1Points > request.Player2Points;
      var winnerEntryId = p1Won ? player1EntryId : p2Id;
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

      var newP1Win = p1Won ? 1 : 0;
      var newP1Loss = p1Won ? 0 : 1;
      var newP2Win = p1Won ? 0 : 1;
      var newP2Loss = p1Won ? 1 : 0;

      var prevP1Win = wasCompleted && oldWinnerEntryId == player1EntryId ? 1 : 0;
      var prevP1Loss = wasCompleted && oldWinnerEntryId == p2Id ? 1 : 0;
      var prevP2Win = wasCompleted && oldWinnerEntryId == p2Id ? 1 : 0;
      var prevP2Loss = wasCompleted && oldWinnerEntryId == player1EntryId ? 1 : 0;

      var deltaP1Win = newP1Win - prevP1Win;
      var deltaP1Loss = newP1Loss - prevP1Loss;
      var deltaP1PointsGiven = request.Player1Points - (wasCompleted ? oldP1Points : 0);
      var deltaP1PointsReceived = request.Player2Points - (wasCompleted ? oldP2Points : 0);
      var deltaP1Three = request.Player1ThreePointFinishes - (wasCompleted ? oldP1Three : 0);
      var deltaP1Two = request.Player1TwoPointFinishes - (wasCompleted ? oldP1Two : 0);
      var deltaP1One = request.Player1OnePointFinishes - (wasCompleted ? oldP1One : 0);

      var deltaP2Win = newP2Win - prevP2Win;
      var deltaP2Loss = newP2Loss - prevP2Loss;
      var deltaP2PointsGiven = request.Player2Points - (wasCompleted ? oldP2Points : 0);
      var deltaP2PointsReceived = request.Player1Points - (wasCompleted ? oldP1Points : 0);
      var deltaP2Three = request.Player2ThreePointFinishes - (wasCompleted ? oldP2Three : 0);
      var deltaP2Two = request.Player2TwoPointFinishes - (wasCompleted ? oldP2Two : 0);
      var deltaP2One = request.Player2OnePointFinishes - (wasCompleted ? oldP2One : 0);

      var isKnockout = !string.Equals(stage, MatchStageValues.Swiss, StringComparison.OrdinalIgnoreCase);

      await ApplyEntryStatsDeltaAsync(
          connection, tx, player1EntryId, request.TournamentId,
          deltaP1Win, deltaP1Loss, deltaP1PointsGiven, deltaP1PointsReceived,
          deltaP1Three, deltaP1Two, deltaP1One, !p1Won && isKnockout, cancellationToken);
      await ApplyEntryStatsDeltaAsync(
          connection, tx, p2Id, request.TournamentId,
          deltaP2Win, deltaP2Loss, deltaP2PointsGiven, deltaP2PointsReceived,
          deltaP2Three, deltaP2Two, deltaP2One, p1Won && isKnockout, cancellationToken);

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

      await ApplyLifetimeStatsDeltaAsync(
          connection, tx, p1PlayerId,
          deltaP1Win, deltaP1Loss, deltaP1PointsGiven, deltaP1PointsReceived,
          deltaP1Three, deltaP1Two, deltaP1One,
          deltaP2Three, deltaP2Two, deltaP2One, cancellationToken);
      await ApplyLifetimeStatsDeltaAsync(
          connection, tx, p2PlayerId,
          deltaP2Win, deltaP2Loss, deltaP2PointsGiven, deltaP2PointsReceived,
          deltaP2Three, deltaP2Two, deltaP2One,
          deltaP1Three, deltaP1Two, deltaP1One, cancellationToken);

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
      int winDelta,
      int lossDelta,
      int pointsGivenDelta,
      int pointsReceivedDelta,
      int threeFinishesDelta,
      int twoFinishesDelta,
      int oneFinishesDelta,
      bool eliminate,
      CancellationToken cancellationToken)
  {
    await using var cmd = new SqliteCommand(
        """
        UPDATE tournament_entries
        SET wins = wins + @winDelta,
            losses = losses + @lossDelta,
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
    cmd.Parameters.AddWithValue("@winDelta", winDelta);
    cmd.Parameters.AddWithValue("@lossDelta", lossDelta);
    cmd.Parameters.AddWithValue("@pointsGiven", pointsGivenDelta);
    cmd.Parameters.AddWithValue("@pointsReceived", pointsReceivedDelta);
    cmd.Parameters.AddWithValue("@threeFinishes", threeFinishesDelta);
    cmd.Parameters.AddWithValue("@twoFinishes", twoFinishesDelta);
    cmd.Parameters.AddWithValue("@oneFinishes", oneFinishesDelta);
    cmd.Parameters.AddWithValue("@eliminate", eliminate ? 1 : 0);
    cmd.Parameters.AddWithValue("@entryId", entryId);
    cmd.Parameters.AddWithValue("@tournamentId", tournamentId);
    await cmd.ExecuteNonQueryAsync(cancellationToken);
  }

  private static async Task ApplyLifetimeStatsDeltaAsync(
      SqliteConnection connection,
      SqliteTransaction tx,
      long playerId,
      int winDelta,
      int lossDelta,
      int pointsGivenDelta,
      int pointsReceivedDelta,
      int threeFinishesDelta,
      int twoFinishesDelta,
      int oneFinishesDelta,
      int threeLostDelta,
      int twoLostDelta,
      int oneLostDelta,
      CancellationToken cancellationToken)
  {
    await using var cmd = new SqliteCommand(
        """
        UPDATE player_lifetime_stats
        SET wins = wins + @winDelta,
            losses = losses + @lossDelta,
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
    cmd.Parameters.AddWithValue("@winDelta", winDelta);
    cmd.Parameters.AddWithValue("@lossDelta", lossDelta);
    cmd.Parameters.AddWithValue("@pointsGiven", pointsGivenDelta);
    cmd.Parameters.AddWithValue("@pointsReceived", pointsReceivedDelta);
    cmd.Parameters.AddWithValue("@threeFinishes", threeFinishesDelta);
    cmd.Parameters.AddWithValue("@twoFinishes", twoFinishesDelta);
    cmd.Parameters.AddWithValue("@oneFinishes", oneFinishesDelta);
    cmd.Parameters.AddWithValue("@threeLost", threeLostDelta);
    cmd.Parameters.AddWithValue("@twoLost", twoLostDelta);
    cmd.Parameters.AddWithValue("@oneLost", oneLostDelta);
    cmd.Parameters.AddWithValue("@playerId", playerId);
    await cmd.ExecuteNonQueryAsync(cancellationToken);
  }

}