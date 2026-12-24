using BeybladeTournamentServer.SocketMessage;
using BeybladeTournamentServer.TournamentLogic;
using Microsoft.Data.Sqlite;

namespace BeybladeTournamentServer.Services;

public sealed class RoundProgressionService
{
  private readonly record struct RoundReadiness(int MatchCount, int IncompleteCount)
  {
    public bool HasMatches => MatchCount > 0;
    public bool IsComplete => HasMatches && IncompleteCount == 0;
  }

  private enum AdvanceResult
  {
    NotReady,
    Advanced,
    AlreadyDone,
    CompletedTournament
  }

  private readonly TournamentDbAccess _db;
  private readonly TournamentQueryService _queryService;
  private readonly SwissPairingEngine _swissEngine;
  private readonly SingleEliminationBracketEngine _bracketEngine;
  private readonly ILogger<RoundProgressionService> _logger;

  public RoundProgressionService(
      TournamentDbAccess db,
      TournamentQueryService queryService,
      SwissPairingEngine swissEngine,
      SingleEliminationBracketEngine bracketEngine,
      ILogger<RoundProgressionService> logger)
  {
    _db = db;
    _queryService = queryService;
    _swissEngine = swissEngine;
    _bracketEngine = bracketEngine;
    _logger = logger;
  }

  /// <summary>
  /// Explicit `/ws` generate-next-round. Requires the current round to be complete.
  /// Generates the next Swiss round, or seeds top cut / completes the event when Swiss is finished,
  /// or advances a knockout round.
  /// </summary>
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
      var result = await AdvanceOnceAsync(
          connection,
          tx,
          tournamentId,
          throwIfNotReady: true,
          cancellationToken);

      if (result is AdvanceResult.AlreadyDone or AdvanceResult.NotReady)
      {
        throw new InvalidOperationException(
            "There is nothing to generate. The current round is incomplete or the next round already exists.");
      }

      await tx.CommitAsync(cancellationToken);
    }
    catch
    {
      await tx.RollbackAsync(cancellationToken);
      throw;
    }

    var snapshot = await _queryService.GetTournamentAsync(tournamentId, cancellationToken);
    return snapshot ?? throw new KeyNotFoundException($"Tournament with ID {tournamentId} not found.");
  }

  /// <summary>
  /// Called from match recording and player drop on the same transaction.
  /// If the current round is fully complete, generates the next Swiss round, seeds top cut,
  /// advances knockout, or marks the tournament completed. Repeats while a generated round
  /// is already fully complete (bye-only rounds).
  /// </summary>
  public async Task TryAdvanceIfRoundCompleteAsync(
      SqliteConnection connection,
      SqliteTransaction tx,
      long tournamentId,
      CancellationToken cancellationToken = default)
  {
    for (var step = 0; step < 16; step++)
    {
      var result = await AdvanceOnceAsync(
          connection,
          tx,
          tournamentId,
          throwIfNotReady: false,
          cancellationToken);

      if (result is not AdvanceResult.Advanced and not AdvanceResult.CompletedTournament)
      {
        return;
      }
    }
  }

  private async Task<AdvanceResult> AdvanceOnceAsync(
      SqliteConnection connection,
      SqliteTransaction tx,
      long tournamentId,
      bool throwIfNotReady,
      CancellationToken cancellationToken)
  {
    string status;
    int swissRoundsTotal;
    int currentRound;
    int topCutSize;
    bool includeThirdPlace;

    await using (var selectTournamentCmd = new SqliteCommand(
        """
        SELECT status, swiss_rounds_total, current_round, top_cut_size, include_third_place_match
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
      topCutSize = reader.GetInt32(3);
      includeThirdPlace = reader.GetInt32(4) != 0;
    }

    if (string.Equals(status, TournamentStatusValues.Completed, StringComparison.OrdinalIgnoreCase))
    {
      if (throwIfNotReady)
      {
        throw new InvalidOperationException("Cannot generate a round for a completed tournament.");
      }

      return AdvanceResult.AlreadyDone;
    }

    if (string.Equals(status, TournamentStatusValues.Swiss, StringComparison.OrdinalIgnoreCase))
    {
      return await AdvanceSwissAsync(
          connection,
          tx,
          tournamentId,
          swissRoundsTotal,
          currentRound,
          topCutSize,
          throwIfNotReady,
          cancellationToken);
    }

    if (string.Equals(status, TournamentStatusValues.TopCut, StringComparison.OrdinalIgnoreCase))
    {
      return await AdvanceKnockoutAsync(
          connection,
          tx,
          tournamentId,
          currentRound,
          includeThirdPlace,
          throwIfNotReady,
          cancellationToken);
    }

    if (throwIfNotReady)
    {
      throw new InvalidOperationException(
          $"Cannot generate a round when tournament status is '{status}'.");
    }

    return AdvanceResult.NotReady;
  }

  private async Task<AdvanceResult> AdvanceSwissAsync(
      SqliteConnection connection,
      SqliteTransaction tx,
      long tournamentId,
      int swissRoundsTotal,
      int currentRound,
      int topCutSize,
      bool throwIfNotReady,
      CancellationToken cancellationToken)
  {
    var roundDescription = $"Round {currentRound}";
    var isReady = await IsRoundCompleteAsync(
        connection,
        tx,
        tournamentId,
        MatchStageValues.Swiss,
        currentRound,
        roundDescription,
        $"{roundDescription} has no matches to complete before generating the next round.",
        throwIfNotReady,
        cancellationToken);

    if (!isReady)
    {
      return AdvanceResult.NotReady;
    }

    // With fewer than two players left there is nobody to pair, so the event is over.
    if (await CountActiveEntriesAsync(connection, tx, tournamentId, cancellationToken) < 2)
    {
      await CompleteTournamentAsync(connection, tx, tournamentId, cancellationToken);
      return AdvanceResult.CompletedTournament;
    }

    if (swissRoundsTotal > 0 && currentRound < swissRoundsTotal)
    {
      var nextRoundNumber = currentRound + 1;
      if (await RoundHasMatchesAsync(
              connection,
              tx,
              tournamentId,
              MatchStageValues.Swiss,
              nextRoundNumber,
              cancellationToken))
      {
        await SetCurrentRoundAsync(connection, tx, tournamentId, nextRoundNumber, cancellationToken);
        return AdvanceResult.AlreadyDone;
      }

      await GenerateSwissRoundAsync(
          connection,
          tx,
          tournamentId,
          nextRoundNumber,
          cancellationToken);
      return AdvanceResult.Advanced;
    }

    return await FinishSwissAsync(
        connection,
        tx,
        tournamentId,
        topCutSize,
        cancellationToken);
  }

  private async Task GenerateSwissRoundAsync(
      SqliteConnection connection,
      SqliteTransaction tx,
      long tournamentId,
      int nextRoundNumber,
      CancellationToken cancellationToken)
  {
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
            is_eliminated,
            is_dropped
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
            IsEliminated: reader.GetInt32(7) != 0,
            IsDropped: reader.GetInt32(8) != 0));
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

    var plannedMatches = _swissEngine.CreateNextRound(
        nextRoundNumber,
        playerStates,
        priorOpponents);

    await MatchWriter.InsertPlannedMatchesAsync(
        connection,
        tx,
        tournamentId,
        plannedMatches,
        cancellationToken);

    await SetCurrentRoundAsync(connection, tx, tournamentId, nextRoundNumber, cancellationToken);

    _logger.LogInformation(
        "Generated Swiss round {RoundNumber} for tournament {TournamentId} with {Count} matches.",
        nextRoundNumber,
        tournamentId,
        plannedMatches.Count);
  }

  private async Task<AdvanceResult> FinishSwissAsync(
      SqliteConnection connection,
      SqliteTransaction tx,
      long tournamentId,
      int topCutSize,
      CancellationToken cancellationToken)
  {
    if (await RoundHasMatchesAsync(
            connection,
            tx,
            tournamentId,
            MatchStageValues.TopCut,
            1,
            cancellationToken))
    {
      await SetTournamentStageAsync(connection, tx, tournamentId, TournamentStatusValues.TopCut, 1, cancellationToken);
      return AdvanceResult.AlreadyDone;
    }

    var seededEntryIds = await LoadTopCutSeedsAsync(
        connection,
        tx,
        tournamentId,
        topCutSize,
        cancellationToken);

    if (topCutSize >= 2 && seededEntryIds.Count >= 2)
    {
      var cutSize = Math.Min(topCutSize, seededEntryIds.Count);
      var cut = seededEntryIds.Take(cutSize).ToList();
      var plannedMatches = _bracketEngine.CreateOpeningRound(cut);
      var droppedIds = await LoadDroppedEntryIdsAsync(
          connection,
          tx,
          tournamentId,
          cancellationToken);
      plannedMatches = AutomaticByeHandler.CollapseDroppedSides(plannedMatches, droppedIds).ToList();

      await MarkPlayersOutsideCutEliminatedAsync(
          connection,
          tx,
          tournamentId,
          cut,
          cancellationToken);

      await MatchWriter.InsertPlannedMatchesAsync(
          connection,
          tx,
          tournamentId,
          plannedMatches,
          cancellationToken);

      await SetTournamentStageAsync(connection, tx, tournamentId, TournamentStatusValues.TopCut, 1, cancellationToken);

      _logger.LogInformation(
          "Seeded top cut of {CutSize} for tournament {TournamentId} with {MatchCount} opening matches.",
          cut.Count,
          tournamentId,
          plannedMatches.Count);

      return AdvanceResult.Advanced;
    }

    await CompleteTournamentAsync(connection, tx, tournamentId, cancellationToken);
    _logger.LogInformation(
        "Completed Swiss-only tournament {TournamentId} after the final Swiss round.",
        tournamentId);
    return AdvanceResult.CompletedTournament;
  }

  private async Task<AdvanceResult> AdvanceKnockoutAsync(
      SqliteConnection connection,
      SqliteTransaction tx,
      long tournamentId,
      int currentRound,
      bool includeThirdPlace,
      bool throwIfNotReady,
      CancellationToken cancellationToken)
  {
    var roundDescription = $"Knockout round {currentRound}";
    var isReady = await IsRoundCompleteAsync(
        connection,
        tx,
        tournamentId,
        MatchStageValues.TopCut,
        currentRound,
        roundDescription,
        $"{roundDescription} has no matches to complete.",
        throwIfNotReady,
        cancellationToken);

    if (!isReady)
    {
      return AdvanceResult.NotReady;
    }

    var completed = await LoadCompletedBracketMatchesAsync(
        connection,
        tx,
        tournamentId,
        currentRound,
        cancellationToken);

    if (completed.Count == 0)
    {
      await CompleteTournamentAsync(connection, tx, tournamentId, cancellationToken);
      _logger.LogWarning("Completed tournament {TournamentId}: no players remain in the bracket.", tournamentId);
      return AdvanceResult.CompletedTournament;
    }

    // The final is the last round of the original bracket, not simply a round with one
    // match: dropped players can leave a semifinal round with a single survivor.
    var totalRounds = await GetKnockoutRoundCountAsync(connection, tx, tournamentId, cancellationToken);
    if (currentRound >= totalRounds)
    {
      return await FinishOrWaitForThirdPlaceAsync(
          connection,
          tx,
          tournamentId,
          currentRound,
          includeThirdPlace,
          cancellationToken);
    }

    var nextRoundNumber = currentRound + 1;
    if (await RoundHasMatchesAsync(
            connection,
            tx,
            tournamentId,
            MatchStageValues.TopCut,
            nextRoundNumber,
            cancellationToken))
    {
      await SetCurrentRoundAsync(connection, tx, tournamentId, nextRoundNumber, cancellationToken);
      return AdvanceResult.AlreadyDone;
    }

    var plannedMatches = _bracketEngine.CreateNextRound(nextRoundNumber, completed);
    var droppedIds = await LoadDroppedEntryIdsAsync(
        connection,
        tx,
        tournamentId,
        cancellationToken);
    var collapsed = AutomaticByeHandler.CollapseDroppedSides(plannedMatches, droppedIds);

    if (collapsed.Count == 0)
    {
      await CompleteTournamentAsync(connection, tx, tournamentId, cancellationToken);
      _logger.LogInformation(
          "Completed tournament {TournamentId}: next knockout round had no remaining players after byes.",
          tournamentId);
      return AdvanceResult.CompletedTournament;
    }

    await MatchWriter.InsertPlannedMatchesAsync(
        connection,
        tx,
        tournamentId,
        collapsed,
        cancellationToken);

    if (includeThirdPlace && nextRoundNumber == totalRounds)
    {
      await TryInsertThirdPlaceAsync(
          connection,
          tx,
          tournamentId,
          nextRoundNumber,
          completed,
          cancellationToken);
    }

    await SetCurrentRoundAsync(connection, tx, tournamentId, nextRoundNumber, cancellationToken);

    _logger.LogInformation(
        "Generated knockout round {RoundNumber} for tournament {TournamentId} with {Count} matches.",
        nextRoundNumber,
        tournamentId,
        plannedMatches.Count);

    return AdvanceResult.Advanced;
  }

  private async Task<AdvanceResult> FinishOrWaitForThirdPlaceAsync(
      SqliteConnection connection,
      SqliteTransaction tx,
      long tournamentId,
      int finalRoundNumber,
      bool includeThirdPlace,
      CancellationToken cancellationToken)
  {
    if (includeThirdPlace)
    {
      var thirdPlaceReadiness = await GetRoundReadinessAsync(
          connection,
          tx,
          tournamentId,
          MatchStageValues.ThirdPlace,
          finalRoundNumber,
          cancellationToken);

      if (!thirdPlaceReadiness.HasMatches)
      {
        var semis = await LoadCompletedBracketMatchesAsync(
            connection,
            tx,
            tournamentId,
            finalRoundNumber - 1,
            cancellationToken);
        var created = await TryInsertThirdPlaceAsync(
            connection,
            tx,
            tournamentId,
            finalRoundNumber,
            semis,
            cancellationToken);
        if (created)
        {
          return AdvanceResult.Advanced;
        }
      }
      else if (!thirdPlaceReadiness.IsComplete)
      {
        return AdvanceResult.NotReady;
      }
    }

    await CompleteTournamentAsync(connection, tx, tournamentId, cancellationToken);
    _logger.LogInformation("Completed tournament {TournamentId} after the final.", tournamentId);
    return AdvanceResult.CompletedTournament;
  }

  private async Task<bool> TryInsertThirdPlaceAsync(
      SqliteConnection connection,
      SqliteTransaction tx,
      long tournamentId,
      int roundNumber,
      IReadOnlyList<CompletedBracketMatch> semifinals,
      CancellationToken cancellationToken)
  {
    if (semifinals.Count != 2 || semifinals.Any(match => match.LoserEntryId is null))
    {
      return false;
    }

    if (await RoundHasMatchesAsync(
            connection,
            tx,
            tournamentId,
            MatchStageValues.ThirdPlace,
            roundNumber,
            cancellationToken))
    {
      return false;
    }

    PlannedMatch thirdPlace;
    try
    {
      thirdPlace = _bracketEngine.CreateThirdPlaceMatch(roundNumber, semifinals);
    }
    catch (InvalidOperationException ex)
    {
      _logger.LogInformation(
          ex,
          "Skipping third-place match for tournament {TournamentId}.",
          tournamentId);
      return false;
    }

    var droppedIds = await LoadDroppedEntryIdsAsync(connection, tx, tournamentId, cancellationToken);
    var resolved = AutomaticByeHandler.CollapseDroppedSides(new[] { thirdPlace }, droppedIds);
    if (resolved.Count == 0)
    {
      return false;
    }

    await MatchWriter.InsertPlannedMatchesAsync(
        connection,
        tx,
        tournamentId,
        resolved,
        cancellationToken);

    _logger.LogInformation(
        "Created third-place match for tournament {TournamentId} in round {RoundNumber}.",
        tournamentId,
        roundNumber);
    return true;
  }

  /// <summary>
  /// Undoes automatically generated knockout rounds after <paramref name="roundNumber"/> so a
  /// mis-entered result can be corrected. Pass 0 to undo the whole top cut and return to Swiss.
  /// Returns false, changing nothing, if any of those matches has really been played.
  /// The caller must record its result and then call <see cref="TryAdvanceIfRoundCompleteAsync"/>.
  /// </summary>
  public async Task<bool> TryRewindKnockoutAsync(
      SqliteConnection connection,
      SqliteTransaction tx,
      long tournamentId,
      int roundNumber,
      CancellationToken cancellationToken = default)
  {
    var generated = new List<(long WinnerEntryId, bool IsBye)>();
    await using (var selectCmd = new SqliteCommand(
        """
        SELECT player2_entry_id, winner_entry_id, is_completed
        FROM matches
        WHERE tournament_id = @tournamentId AND stage <> @swiss AND round_number > @roundNumber;
        """,
        connection,
        tx))
    {
      selectCmd.Parameters.AddWithValue("@tournamentId", tournamentId);
      selectCmd.Parameters.AddWithValue("@swiss", MatchStageValues.Swiss);
      selectCmd.Parameters.AddWithValue("@roundNumber", roundNumber);
      await using var reader = await selectCmd.ExecuteReaderAsync(cancellationToken);
      while (await reader.ReadAsync(cancellationToken))
      {
        var isBye = reader.IsDBNull(0);
        var isCompleted = reader.GetInt32(2) != 0;
        if (isCompleted && !isBye)
        {
          return false;
        }

        generated.Add((reader.IsDBNull(1) ? 0 : reader.GetInt64(1), isBye));
      }
    }

    if (generated.Count == 0)
    {
      return true;
    }

    foreach (var match in generated.Where(match => match.IsBye && match.WinnerEntryId > 0))
    {
      await MatchWriter.RevokeByeStatsAsync(connection, tx, match.WinnerEntryId, cancellationToken);
    }

    await using (var deleteCmd = new SqliteCommand(
        """
        DELETE FROM matches
        WHERE tournament_id = @tournamentId AND stage <> @swiss AND round_number > @roundNumber;

        UPDATE tournaments SET completed_at = NULL WHERE id = @tournamentId;
        """,
        connection,
        tx))
    {
      deleteCmd.Parameters.AddWithValue("@tournamentId", tournamentId);
      deleteCmd.Parameters.AddWithValue("@swiss", MatchStageValues.Swiss);
      deleteCmd.Parameters.AddWithValue("@roundNumber", roundNumber);
      await deleteCmd.ExecuteNonQueryAsync(cancellationToken);
    }

    if (roundNumber > 0)
    {
      await SetTournamentStageAsync(
          connection, tx, tournamentId, TournamentStatusValues.TopCut, roundNumber, cancellationToken);
    }
    else
    {
      await using var reopenCmd = new SqliteCommand(
          """
          UPDATE tournament_entries SET is_eliminated = 0
          WHERE tournament_id = @tournamentId AND is_dropped = 0;

          UPDATE tournaments
          SET status = @swiss,
              current_round = (SELECT MAX(round_number) FROM matches
                               WHERE tournament_id = @tournamentId AND stage = @swissStage)
          WHERE id = @tournamentId;
          """,
          connection,
          tx);
      reopenCmd.Parameters.AddWithValue("@tournamentId", tournamentId);
      reopenCmd.Parameters.AddWithValue("@swiss", TournamentStatusValues.Swiss);
      reopenCmd.Parameters.AddWithValue("@swissStage", MatchStageValues.Swiss);
      await reopenCmd.ExecuteNonQueryAsync(cancellationToken);
    }

    _logger.LogInformation(
        "Rewound {Count} generated knockout match(es) after round {RoundNumber} of tournament {TournamentId}.",
        generated.Count,
        roundNumber,
        tournamentId);
    return true;
  }

  private static async Task<int> CountActiveEntriesAsync(
      SqliteConnection connection,
      SqliteTransaction tx,
      long tournamentId,
      CancellationToken cancellationToken)
  {
    await using var cmd = new SqliteCommand(
        "SELECT COUNT(*) FROM tournament_entries WHERE tournament_id = @tournamentId AND is_dropped = 0;",
        connection,
        tx);
    cmd.Parameters.AddWithValue("@tournamentId", tournamentId);
    return Convert.ToInt32(await cmd.ExecuteScalarAsync(cancellationToken));
  }

  private static async Task<int> GetKnockoutRoundCountAsync(
      SqliteConnection connection,
      SqliteTransaction tx,
      long tournamentId,
      CancellationToken cancellationToken)
  {
    await using var cmd = new SqliteCommand(
        """
        SELECT COALESCE(MAX(bracket_slot), 1) FROM matches
        WHERE tournament_id = @tournamentId AND stage = @stage AND round_number = 1;
        """,
        connection,
        tx);
    cmd.Parameters.AddWithValue("@tournamentId", tournamentId);
    cmd.Parameters.AddWithValue("@stage", MatchStageValues.TopCut);
    var openingSlots = Convert.ToInt32(await cmd.ExecuteScalarAsync(cancellationToken));

    var rounds = 1;
    for (var slots = 1; slots < openingSlots; slots *= 2)
    {
      rounds++;
    }

    return rounds;
  }

  private static async Task<bool> IsRoundCompleteAsync(
      SqliteConnection connection,
      SqliteTransaction tx,
      long tournamentId,
      string stage,
      int roundNumber,
      string roundDescription,
      string noMatchesMessage,
      bool throwIfNotReady,
      CancellationToken cancellationToken)
  {
    var readiness = await GetRoundReadinessAsync(
        connection, tx, tournamentId, stage, roundNumber, cancellationToken);

    if (!readiness.HasMatches)
    {
      if (throwIfNotReady)
      {
        throw new InvalidOperationException(noMatchesMessage);
      }

      return false;
    }

    if (!readiness.IsComplete)
    {
      if (throwIfNotReady)
      {
        throw new InvalidOperationException(
            $"{roundDescription} still has {readiness.IncompleteCount} unfinished match(es).");
      }

      return false;
    }

    return true;
  }

  private static async Task<RoundReadiness> GetRoundReadinessAsync(
      SqliteConnection connection,
      SqliteTransaction tx,
      long tournamentId,
      string stage,
      int roundNumber,
      CancellationToken cancellationToken)
  {
    var (matchCount, incompleteCount) = await CountRoundMatchesAsync(
        connection, tx, tournamentId, stage, roundNumber, cancellationToken);
    return new RoundReadiness(matchCount, incompleteCount);
  }

  private static async Task SetTournamentStageAsync(
      SqliteConnection connection,
      SqliteTransaction tx,
      long tournamentId,
      string status,
      int currentRound,
      CancellationToken cancellationToken)
  {
    await using var cmd = new SqliteCommand(
        """
        UPDATE tournaments
        SET status = @status, current_round = @currentRound
        WHERE id = @tournamentId;
        """,
        connection,
        tx);
    cmd.Parameters.AddWithValue("@status", status);
    cmd.Parameters.AddWithValue("@currentRound", currentRound);
    cmd.Parameters.AddWithValue("@tournamentId", tournamentId);
    await cmd.ExecuteNonQueryAsync(cancellationToken);
  }

  private static async Task<(int MatchCount, int IncompleteCount)> CountRoundMatchesAsync(
      SqliteConnection connection,
      SqliteTransaction tx,
      long tournamentId,
      string stage,
      int roundNumber,
      CancellationToken cancellationToken)
  {
    await using var checkMatchesCmd = new SqliteCommand(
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
        tx);
    checkMatchesCmd.Parameters.AddWithValue("@tournamentId", tournamentId);
    checkMatchesCmd.Parameters.AddWithValue("@stage", stage);
    checkMatchesCmd.Parameters.AddWithValue("@roundNumber", roundNumber);

    await using var reader = await checkMatchesCmd.ExecuteReaderAsync(cancellationToken);
    if (!await reader.ReadAsync(cancellationToken))
    {
      return (0, 0);
    }

    return (reader.GetInt32(0), reader.GetInt32(1));
  }

  private static async Task<bool> RoundHasMatchesAsync(
      SqliteConnection connection,
      SqliteTransaction tx,
      long tournamentId,
      string stage,
      int roundNumber,
      CancellationToken cancellationToken)
  {
    var (count, _) = await CountRoundMatchesAsync(
        connection,
        tx,
        tournamentId,
        stage,
        roundNumber,
        cancellationToken);
    return count > 0;
  }

  private static async Task<List<CompletedBracketMatch>> LoadCompletedBracketMatchesAsync(
      SqliteConnection connection,
      SqliteTransaction tx,
      long tournamentId,
      int roundNumber,
      CancellationToken cancellationToken)
  {
    var completed = new List<CompletedBracketMatch>();
    await using var cmd = new SqliteCommand(
        """
        SELECT bracket_slot, winner_entry_id, player1_entry_id, player2_entry_id
        FROM matches
        WHERE tournament_id = @tournamentId
          AND stage = @stage
          AND round_number = @roundNumber
          AND is_completed = 1
        ORDER BY bracket_slot;
        """,
        connection,
        tx);
    cmd.Parameters.AddWithValue("@tournamentId", tournamentId);
    cmd.Parameters.AddWithValue("@stage", MatchStageValues.TopCut);
    cmd.Parameters.AddWithValue("@roundNumber", roundNumber);

    await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
    while (await reader.ReadAsync(cancellationToken))
    {
      if (reader.IsDBNull(1))
      {
        continue;
      }

      var winnerEntryId = reader.GetInt64(1);
      var player1EntryId = reader.GetInt64(2);
      long? player2EntryId = reader.IsDBNull(3) ? null : reader.GetInt64(3);
      long? loserEntryId = player2EntryId is null
          ? null
          : (player1EntryId == winnerEntryId ? player2EntryId : player1EntryId);

      completed.Add(new CompletedBracketMatch(
          BracketSlot: reader.GetInt32(0),
          WinnerEntryId: winnerEntryId,
          LoserEntryId: loserEntryId));
    }

    return completed;
  }

  private static async Task<List<long>> LoadTopCutSeedsAsync(
      SqliteConnection connection,
      SqliteTransaction tx,
      long tournamentId,
      int topCutSize,
      CancellationToken cancellationToken)
  {
    var entryIds = new List<long>();
    if (topCutSize < 2)
    {
      return entryIds;
    }

    await using var cmd = new SqliteCommand(
        $"""
        SELECT id
        FROM tournament_entries
        WHERE tournament_id = @tournamentId
          AND is_dropped = 0
        ORDER BY
            {TournamentStandingsOrder.Sql};
        """,
        connection,
        tx);
    cmd.Parameters.AddWithValue("@tournamentId", tournamentId);

    await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
    while (await reader.ReadAsync(cancellationToken))
    {
      entryIds.Add(reader.GetInt64(0));
    }

    return entryIds;
  }

  private static async Task MarkPlayersOutsideCutEliminatedAsync(
      SqliteConnection connection,
      SqliteTransaction tx,
      long tournamentId,
      IReadOnlyList<long> cutEntryIds,
      CancellationToken cancellationToken)
  {
    if (cutEntryIds.Count == 0)
    {
      return;
    }

    var placeholders = string.Join(", ", cutEntryIds.Select((_, index) => $"@cut{index}"));
    await using var cmd = new SqliteCommand(
        $"""
        UPDATE tournament_entries
        SET is_eliminated = 1
        WHERE tournament_id = @tournamentId
          AND is_dropped = 0
          AND id NOT IN ({placeholders});
        """,
        connection,
        tx);
    cmd.Parameters.AddWithValue("@tournamentId", tournamentId);
    for (var i = 0; i < cutEntryIds.Count; i++)
    {
      cmd.Parameters.AddWithValue($"@cut{i}", cutEntryIds[i]);
    }

    await cmd.ExecuteNonQueryAsync(cancellationToken);
  }

  private static async Task<HashSet<long>> LoadDroppedEntryIdsAsync(
      SqliteConnection connection,
      SqliteTransaction tx,
      long tournamentId,
      CancellationToken cancellationToken)
  {
    var dropped = new HashSet<long>();
    await using var cmd = new SqliteCommand(
        """
        SELECT id
        FROM tournament_entries
        WHERE tournament_id = @tournamentId AND is_dropped = 1;
        """,
        connection,
        tx);
    cmd.Parameters.AddWithValue("@tournamentId", tournamentId);
    await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
    while (await reader.ReadAsync(cancellationToken))
    {
      dropped.Add(reader.GetInt64(0));
    }

    return dropped;
  }

  private static async Task SetCurrentRoundAsync(
      SqliteConnection connection,
      SqliteTransaction tx,
      long tournamentId,
      int roundNumber,
      CancellationToken cancellationToken)
  {
    await using var updateRoundCmd = new SqliteCommand(
        """
        UPDATE tournaments
        SET current_round = @nextRoundNumber
        WHERE id = @tournamentId;
        """,
        connection,
        tx);
    updateRoundCmd.Parameters.AddWithValue("@nextRoundNumber", roundNumber);
    updateRoundCmd.Parameters.AddWithValue("@tournamentId", tournamentId);
    await updateRoundCmd.ExecuteNonQueryAsync(cancellationToken);
  }

  private static async Task CompleteTournamentAsync(
      SqliteConnection connection,
      SqliteTransaction tx,
      long tournamentId,
      CancellationToken cancellationToken)
  {
    await using var cmd = new SqliteCommand(
        """
        UPDATE tournaments
        SET status = @status, completed_at = @completedAt
        WHERE id = @tournamentId;
        """,
        connection,
        tx);
    cmd.Parameters.AddWithValue("@status", TournamentStatusValues.Completed);
    cmd.Parameters.AddWithValue("@completedAt", DateTimeOffset.UtcNow.ToString("o"));
    cmd.Parameters.AddWithValue("@tournamentId", tournamentId);
    await cmd.ExecuteNonQueryAsync(cancellationToken);
  }
}
