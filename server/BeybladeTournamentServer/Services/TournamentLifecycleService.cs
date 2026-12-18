using System.Text.RegularExpressions;
using BeybladeTournamentServer.SocketMessage;
using BeybladeTournamentServer.TournamentLogic;
using Microsoft.Data.Sqlite;

namespace BeybladeTournamentServer.Services;

public sealed class TournamentLifecycleService
{
  private const int MaxNameLength = 32;
  private static readonly Regex UsernameRegex = new("^[a-z0-9_.-]+$", RegexOptions.Compiled);
  private static readonly Regex DisplayNameRegex = new("^[A-Za-z0-9 _.-]+$", RegexOptions.Compiled);

  private readonly TournamentDbAccess _db;
  private readonly ILogger<TournamentLifecycleService> _logger;
  private readonly TournamentFormatPlanner _formatPlanner;
  private readonly SwissPairingEngine _swissEngine;
  private readonly SingleEliminationBracketEngine _singleEliminationEngine;

  public TournamentLifecycleService(
      TournamentDbAccess db,
      ILogger<TournamentLifecycleService> logger,
      TournamentFormatPlanner formatPlanner,
      SwissPairingEngine swissEngine,
      SingleEliminationBracketEngine singleEliminationEngine)
  {
    _db = db;
    _logger = logger;
    _formatPlanner = formatPlanner;
    _swissEngine = swissEngine;
    _singleEliminationEngine = singleEliminationEngine;
  }

  private static string NormalizeAndValidateUsername(string? rawUsername)
  {
    var username = (rawUsername ?? string.Empty).Trim().ToLowerInvariant();
    if (string.IsNullOrEmpty(username))
    {
      throw new ArgumentException("Each player must have a non-empty username.");
    }

    if (username.Length > MaxNameLength)
    {
      throw new ArgumentException($"Username '{username}' exceeds {MaxNameLength} characters.");
    }

    if (!UsernameRegex.IsMatch(username))
    {
      throw new ArgumentException(
          $"Username '{username}' may only contain letters, numbers, underscores (_), hyphens (-), or periods (.).");
    }

    return username;
  }

  private static string NormalizeAndValidateDisplayName(string? rawDisplayName, string fallbackUsername)
  {
    var candidate = string.IsNullOrWhiteSpace(rawDisplayName)
        ? fallbackUsername
        : rawDisplayName.Trim();

    if (candidate.Length > MaxNameLength)
    {
      throw new ArgumentException($"Display name '{candidate}' exceeds {MaxNameLength} characters.");
    }

    if (!DisplayNameRegex.IsMatch(candidate))
    {
      throw new ArgumentException(
          $"Display name '{candidate}' may only contain letters, numbers, spaces, underscores (_), hyphens (-), or periods (.).");
    }

    return candidate;
  }

  public async Task<CreatedTournamentResult> CreateTournamentAsync(
      StartTournamentRequestPayload request,
      CancellationToken cancellationToken = default)
  {
    var tournamentName = (request.Name ?? string.Empty).Trim();
    if (string.IsNullOrEmpty(tournamentName))
    {
      throw new ArgumentException("Tournament name is required.");
    }

    if (request.Players is null || request.Players.Count < 2)
    {
      throw new ArgumentException("At least 2 players are required.");
    }

    var playerCount = request.Players.Count;
    var normalizedRequest = request.TopCutSize > playerCount
        ? request with { SwissRoundsTotal = 0, TopCutSize = playerCount }
        : request;

    var format = _formatPlanner.CreateFormat(normalizedRequest);

    await using var connection = await _db.OpenConnectionAsync(cancellationToken);
    await using var tx = await TournamentDbAccess.BeginTransactionAsync(connection, cancellationToken);

    try
    {
      var uniquePlayerIds = new List<int>(normalizedRequest.Players.Count);
      var seenPlayerIds = new HashSet<int>();
      var entryToPlayerId = new Dictionary<long, int>();

      foreach (var draft in normalizedRequest.Players)
      {
        var username = NormalizeAndValidateUsername(draft.Username);
        var displayName = NormalizeAndValidateDisplayName(draft.DisplayName, username);

        int playerId;

        await using (var selectCmd = new SqliteCommand(
            "SELECT id FROM players WHERE username = @username LIMIT 1;",
            connection,
            tx))
        {
          selectCmd.Parameters.AddWithValue("@username", username);
          var existing = await selectCmd.ExecuteScalarAsync(cancellationToken);

          if (existing is not null && existing is not DBNull)
          {
            playerId = Convert.ToInt32(existing);

            await using (var updateCmd = new SqliteCommand(
                "UPDATE players SET display_name = @displayName WHERE id = @id;",
                connection,
                tx))
            {
              updateCmd.Parameters.AddWithValue("@displayName", displayName);
              updateCmd.Parameters.AddWithValue("@id", playerId);
              await updateCmd.ExecuteNonQueryAsync(cancellationToken);
            }
          }
          else
          {
            await using var insertPlayerCmd = new SqliteCommand(
                """
                INSERT INTO players (username, display_name)
                VALUES (@username, @displayName);
                SELECT last_insert_rowid();
                """,
                connection,
                tx);
            insertPlayerCmd.Parameters.AddWithValue("@username", username);
            insertPlayerCmd.Parameters.AddWithValue("@displayName", displayName);

            var insertedId = await insertPlayerCmd.ExecuteScalarAsync(cancellationToken);
            playerId = Convert.ToInt32(insertedId);
          }
        }

        await using (var ensureStatsCmd = new SqliteCommand(
            @"INSERT OR IGNORE INTO player_lifetime_stats (player_id) VALUES (@playerId);",
            connection,
            tx))
        {
          ensureStatsCmd.Parameters.AddWithValue("@playerId", playerId);
          await ensureStatsCmd.ExecuteNonQueryAsync(cancellationToken);
        }

        if (seenPlayerIds.Add(playerId))
        {
          uniquePlayerIds.Add(playerId);
        }
      }

      if (uniquePlayerIds.Count < 2)
      {
        throw new ArgumentException("At least 2 distinct players are required.");
      }

      var initialStatus = format.StartMode == TournamentStartMode.SingleElimination
          ? TournamentStatusValues.TopCut
          : TournamentStatusValues.Swiss;

      long tournamentId;
      await using (var insertTournamentCmd = new SqliteCommand(
          """
          INSERT INTO tournaments (name, status, swiss_rounds_total, current_round, top_cut_size, include_third_place_match)
          VALUES (@name, @status, @swissRounds, 1, @topCutSize, @includeThirdPlaceMatch);
          SELECT last_insert_rowid();
          """,
          connection,
          tx))
      {
        insertTournamentCmd.Parameters.AddWithValue("@name", tournamentName);
        insertTournamentCmd.Parameters.AddWithValue("@status", initialStatus);
        insertTournamentCmd.Parameters.AddWithValue("@swissRounds", format.SwissRounds);
        insertTournamentCmd.Parameters.AddWithValue("@topCutSize", format.TopCutSize);
        insertTournamentCmd.Parameters.AddWithValue(
            "@includeThirdPlaceMatch",
            format.IncludeThirdPlaceMatch ? 1 : 0);

        var insertedTournamentId = await insertTournamentCmd.ExecuteScalarAsync(cancellationToken);
        tournamentId = Convert.ToInt64(insertedTournamentId);
      }

      var seededEntries = new List<(long EntryId, int Seed)>(uniquePlayerIds.Count);
      for (var i = 0; i < uniquePlayerIds.Count; i++)
      {
        var seed = i + 1;
        var playerId = uniquePlayerIds[i];

        await using var insertEntryCmd = new SqliteCommand(
            """
            INSERT INTO tournament_entries (tournament_id, player_id, seed)
            VALUES (@tournamentId, @playerId, @seed);
            SELECT last_insert_rowid();
            """,
            connection,
            tx);
        insertEntryCmd.Parameters.AddWithValue("@tournamentId", tournamentId);
        insertEntryCmd.Parameters.AddWithValue("@playerId", playerId);
        insertEntryCmd.Parameters.AddWithValue("@seed", seed);

        var insertedEntryId = Convert.ToInt64(await insertEntryCmd.ExecuteScalarAsync(cancellationToken));
        seededEntries.Add((insertedEntryId, seed));
        entryToPlayerId[insertedEntryId] = playerId;
      }

      var plannedMatches = GenerateOpeningRound(seededEntries, format.StartMode);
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
              WHERE id = @entryId;
              """,
              connection,
              tx);
          byeRecipientCmd.Parameters.AddWithValue("@entryId", plannedMatch.Player1EntryId);
          await byeRecipientCmd.ExecuteNonQueryAsync(cancellationToken);

          if (entryToPlayerId.TryGetValue(plannedMatch.Player1EntryId, out var byePlayerId))
          {
            await using var byeLifetimeCmd = new SqliteCommand(
                """
                INSERT OR IGNORE INTO player_lifetime_stats (player_id)
                VALUES (@playerId);
                UPDATE player_lifetime_stats
                SET wins = wins + 1, byes = byes + 1
                WHERE player_id = @playerId;
                """,
                connection,
                tx);
            byeLifetimeCmd.Parameters.AddWithValue("@playerId", byePlayerId);
            await byeLifetimeCmd.ExecuteNonQueryAsync(cancellationToken);
          }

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

      await tx.CommitAsync(cancellationToken);

      _logger.LogInformation(
          "Created tournament {TournamentId} ({Name}) with {Count} players in SQLite.",
          tournamentId,
          tournamentName,
          uniquePlayerIds.Count);

      return new CreatedTournamentResult(
          Convert.ToInt32(tournamentId),
          tournamentName,
          format.SwissRounds,
          format.TopCutSize,
          uniquePlayerIds.Count);
    }
    catch
    {
      await tx.RollbackAsync(cancellationToken);
      throw;
    }
  }

  private IReadOnlyList<PlannedMatch> GenerateOpeningRound(
      IReadOnlyList<(long EntryId, int Seed)> seededEntries,
      TournamentStartMode startMode)
  {
    if (startMode == TournamentStartMode.SwissOnly || startMode == TournamentStartMode.SwissThenTopCut)
    {
      var states = seededEntries
          .Select(e => new TournamentPlayerState(
              EntryId: e.EntryId,
              Seed: e.Seed,
              Wins: 0,
              Losses: 0,
              Byes: 0,
              PointsGiven: 0,
              PointsReceived: 0,
              IsEliminated: false))
          .ToList();

      return _swissEngine.CreateRoundOne(states);
    }

    if (startMode == TournamentStartMode.SingleElimination)
    {
      var orderedEntryIds = seededEntries
          .OrderBy(e => e.Seed)
          .Select(e => e.EntryId)
          .ToList();

      return _singleEliminationEngine.CreateOpeningRound(orderedEntryIds);
    }

    throw new InvalidOperationException("Unknown tournament start mode.");
  }
}