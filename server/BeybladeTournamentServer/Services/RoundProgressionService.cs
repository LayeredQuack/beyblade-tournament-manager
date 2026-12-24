using BeybladeTournamentServer.SocketMessage;
using BeybladeTournamentServer.TournamentLogic;
using Microsoft.Data.Sqlite;

namespace BeybladeTournamentServer.Services;

/// <summary>
/// Carries out the steps chosen by <see cref="TournamentProgression"/>. Loads the tournament,
/// asks the rules what comes next and saves the answer.
/// </summary>
public sealed class RoundProgressionService
{
  /// <summary>Far more rounds than any event has; stops a rules mistake from looping forever.</summary>
  private const int MaxSteps = 16;

  private readonly TournamentDbAccess _db;
  private readonly TournamentQueryService _queryService;
  private readonly TournamentProgression _progression;
  private readonly ILogger<RoundProgressionService> _logger;

  public RoundProgressionService(
      TournamentDbAccess db,
      TournamentQueryService queryService,
      TournamentProgression progression,
      ILogger<RoundProgressionService> logger)
  {
    _db = db;
    _queryService = queryService;
    _progression = progression;
    _logger = logger;
  }

  /// <summary>
  /// Explicit `/ws` generate-next-round. Requires the current round to be complete, and
  /// explains why when there is nothing to generate.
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
      switch (await AdvanceOnceAsync(connection, tx, tournamentId, cancellationToken))
      {
        case ProgressionStep.Wait wait:
          throw new InvalidOperationException(wait.Reason);
        case ProgressionStep.MoveTo:
          throw new InvalidOperationException(TournamentProgression.NothingToGenerate);
      }

      await StadiumAssigner.AssignAsync(connection, tx, tournamentId, cancellationToken);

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
    for (var count = 0; count < MaxSteps; count++)
    {
      var step = await AdvanceOnceAsync(connection, tx, tournamentId, cancellationToken);
      if (step is not ProgressionStep.StartRound)
      {
        break;
      }
    }

    await StadiumAssigner.AssignAsync(connection, tx, tournamentId, cancellationToken);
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
    var state = await ProgressionStore.LoadAsync(connection, tx, tournamentId, cancellationToken);
    if (!TournamentProgression.CanRewindKnockout(state.Matches, roundNumber))
    {
      return false;
    }

    var generated = state.Matches
        .Where(match => match.Stage != MatchStageValues.Swiss && match.RoundNumber > roundNumber)
        .ToList();
    if (generated.Count == 0)
    {
      return true;
    }

    await ProgressionStore.RemoveKnockoutRoundsAfterAsync(connection, tx, tournamentId, roundNumber, cancellationToken);
    await PlayerStatistics.RecalculateAsync(connection, tx, tournamentId, cancellationToken);

    if (roundNumber > 0)
    {
      await ProgressionStore.MoveToAsync(
          connection, tx, tournamentId, TournamentStatusValues.TopCut, roundNumber, cancellationToken);
    }
    else
    {
      var lastSwissRound = state.Matches
          .Where(match => match.Stage == MatchStageValues.Swiss)
          .Max(match => match.RoundNumber);
      await ProgressionStore.ClearEliminationsAsync(connection, tx, tournamentId, cancellationToken);
      await ProgressionStore.MoveToAsync(
          connection, tx, tournamentId, TournamentStatusValues.Swiss, lastSwissRound, cancellationToken);
    }

    _logger.LogInformation(
        "Rewound {Count} generated knockout match(es) after round {RoundNumber} of tournament {TournamentId}.",
        generated.Count,
        roundNumber,
        tournamentId);
    return true;
  }

  private async Task<ProgressionStep> AdvanceOnceAsync(
      SqliteConnection connection,
      SqliteTransaction tx,
      long tournamentId,
      CancellationToken cancellationToken)
  {
    var state = await ProgressionStore.LoadAsync(connection, tx, tournamentId, cancellationToken);
    var step = _progression.DecideNext(state);

    switch (step)
    {
      case ProgressionStep.MoveTo next:
        await ProgressionStore.MoveToAsync(
            connection, tx, tournamentId, next.Status, next.RoundNumber, cancellationToken);
        break;

      case ProgressionStep.StartRound round:
        await ProgressionStore.StartRoundAsync(connection, tx, tournamentId, round, cancellationToken);
        _logger.LogInformation(
            "Started {Stage} round {RoundNumber} of tournament {TournamentId} with {Count} matches.",
            round.Status,
            round.RoundNumber,
            tournamentId,
            round.Matches.Count);
        break;

      case ProgressionStep.Finish finish:
        await ProgressionStore.FinishAsync(connection, tx, tournamentId, cancellationToken);
        _logger.LogInformation("Completed tournament {TournamentId}: {Reason}.", tournamentId, finish.Reason);
        break;
    }

    return step;
  }
}
