using BeybladeTournamentServer.SocketMessage;
using BeybladeTournamentServer.TournamentLogic;
using Microsoft.Data.Sqlite;

namespace BeybladeTournamentServer.Services;

public sealed class RoundProgressionService
{
  private readonly TournamentDbAccess _db;
  private readonly TournamentQueryService _queryService;
  private readonly SwissPairingEngine _swissEngine;
  private readonly ILogger<RoundProgressionService> _logger;

  public RoundProgressionService(
      TournamentDbAccess db,
      TournamentQueryService queryService,
      SwissPairingEngine swissEngine,
      ILogger<RoundProgressionService> logger)
  {
    _db = db;
    _queryService = queryService;
    _swissEngine = swissEngine;
    _logger = logger;
  }

  public async Task<TournamentSnapshot> GenerateNextRoundAsync(
      long tournamentId,
      CancellationToken cancellationToken = default)
  {
    if (tournamentId <= 0)
    {
      throw new ArgumentException("Tournament ID must be a positive integer.");
    }

    await using var connection = await _db.OpenConnectionAsync(cancellationToken);
    await using var tx = await TournamentDbAccess.BeginTransactionAsync(connection, cancellationToken);

    try
    {
      string status;
      int swissRoundsTotal;
      int currentRound;

      await using (var selectTournamentCmd = new SqliteCommand(
          """
                SELECT status, swiss_rounds_total, current_round
                FROM tournaments
                WHERE id = @tournamentId
                LIMIT 1;
                """,
          connection,
          tx))
      {
        selectTournamentCmd.Parameters.AddWithValue("@tournamentId", tournamentId);
        await using var reader = await selectTournamentCmd.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
          throw new KeyNotFoundException($"Tournament with ID {tournamentId} not found.");
        }

        status = reader.GetString(0);
        swissRoundsTotal = reader.GetInt32(1);
        currentRound = reader.GetInt32(2);
      }

      if (!string.Equals(status, TournamentStatusValues.Swiss, StringComparison.OrdinalIgnoreCase))
      {
        throw new InvalidOperationException(
            $"Cannot generate a Swiss round when tournament status is '{status}'.");
      }

      if (swissRoundsTotal > 0 && currentRound >= swissRoundsTotal)
      {
        throw new InvalidOperationException(
            $"All {swissRoundsTotal} Swiss rounds have already been generated.");
      }

      var incompleteCount = 0;
      var currentRoundMatchCount = 0;

      await using (var checkMatchesCmd = new SqliteCommand(
          """
                SELECT
                    COUNT(*),
                    COALESCE(SUM(CASE WHEN is_completed = 0 THEN 1 ELSE 0 END), 0)
                FROM matches
                WHERE tournament_id = @tournamentId
                  AND stage = @stage
                  AND round_number = @roundNumber;
                """,
          connection,
          tx))
      {
        checkMatchesCmd.Parameters.AddWithValue("@tournamentId", tournamentId);
        checkMatchesCmd.Parameters.AddWithValue("@stage", MatchStageValues.Swiss);
        checkMatchesCmd.Parameters.AddWithValue("@roundNumber", currentRound);

        await using var reader = await checkMatchesCmd.ExecuteReaderAsync(cancellationToken);
        if (await reader.ReadAsync(cancellationToken))
        {
          currentRoundMatchCount = reader.GetInt32(0);
          incompleteCount = reader.GetInt32(1);
        }
      }

      if (currentRoundMatchCount == 0)
      {
        throw new InvalidOperationException(
            $"Round {currentRound} has no matches to complete before generating the next round.");
      }

      if (incompleteCount > 0)
      {
        throw new InvalidOperationException(
            $"Round {currentRound} still has {incompleteCount} unfinished match(es).");
      }

      var playerStates = new List<TournamentPlayerState>();
      await using (var entriesCmd = new SqliteCommand(
          """
                SELECT
                    id,
                    seed,
                    wins,
                    losses,
                    byes,
                    points_given,
                    points_received,
                    is_eliminated
                FROM tournament_entries
                WHERE tournament_id = @tournamentId;
                """,
          connection,
          tx))
      {
        entriesCmd.Parameters.AddWithValue("@tournamentId", tournamentId);
        await using var reader = await entriesCmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
          playerStates.Add(new TournamentPlayerState(
              EntryId: reader.GetInt64(0),
              Seed: reader.GetInt32(1),
              Wins: reader.GetInt32(2),
              Losses: reader.GetInt32(3),
              Byes: reader.GetInt32(4),
              PointsGiven: reader.GetInt32(5),
              PointsReceived: reader.GetInt32(6),
              IsEliminated: reader.GetInt32(7) != 0));
        }
      }

      var priorOpponents = new HashSet<OpponentPair>();
      await using (var priorCmd = new SqliteCommand(
          """
                SELECT player1_entry_id, player2_entry_id
                FROM matches
                WHERE tournament_id = @tournamentId
                  AND player2_entry_id IS NOT NULL;
                """,
          connection,
          tx))
      {
        priorCmd.Parameters.AddWithValue("@tournamentId", tournamentId);
        await using var reader = await priorCmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
          priorOpponents.Add(OpponentPair.Create(
              reader.GetInt64(0),
              reader.GetInt64(1)));
        }
      }

      var nextRoundNumber = currentRound + 1;
      var plannedMatches = _swissEngine.CreateNextRound(
          nextRoundNumber,
          playerStates,
          priorOpponents);

      var utcNowIso = DateTimeOffset.UtcNow.ToString("o");

      foreach (var plannedMatch in plannedMatches)
      {
        long? player2EntryId = plannedMatch.Player2EntryId;
        long? winnerEntryId = null;
        var isCompleted = false;
        string? completedAt = null;

        if (plannedMatch.IsBye)
        {
          await using var byeRecipientCmd = new SqliteCommand(
              """
                        UPDATE tournament_entries
                        SET wins = wins + 1, byes = byes + 1
                        WHERE id = @entryId AND tournament_id = @tournamentId;
                        """,
              connection,
              tx);
          byeRecipientCmd.Parameters.AddWithValue("@entryId", plannedMatch.Player1EntryId);
          byeRecipientCmd.Parameters.AddWithValue("@tournamentId", tournamentId);
          await byeRecipientCmd.ExecuteNonQueryAsync(cancellationToken);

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

      await using (var updateRoundCmd = new SqliteCommand(
          """
                UPDATE tournaments
                SET current_round = @nextRoundNumber
                WHERE id = @tournamentId;
                """,
          connection,
          tx))
      {
        updateRoundCmd.Parameters.AddWithValue("@nextRoundNumber", nextRoundNumber);
        updateRoundCmd.Parameters.AddWithValue("@tournamentId", tournamentId);
        await updateRoundCmd.ExecuteNonQueryAsync(cancellationToken);
      }

      await tx.CommitAsync(cancellationToken);

      _logger.LogInformation(
          "Generated Swiss round {RoundNumber} for tournament {TournamentId} with {Count} matches.",
          nextRoundNumber,
          tournamentId,
          plannedMatches.Count);
    }
    catch
    {
      await tx.RollbackAsync(cancellationToken);
      throw;
    }

    var snapshot = await _queryService.GetTournamentAsync(tournamentId, cancellationToken);
    return snapshot ?? throw new KeyNotFoundException($"Tournament with ID {tournamentId} not found.");
  }
}