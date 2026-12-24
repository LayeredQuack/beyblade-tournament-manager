using System.Text.RegularExpressions;
using BeybladeTournamentServer.SocketMessage;
using BeybladeTournamentServer.TournamentLogic;
using Microsoft.Data.Sqlite;

namespace BeybladeTournamentServer.Services;

/// <summary>
/// Mid-event edits: tournament settings, dropping a blader (opponent receives a bye),
/// and substituting a different player onto an existing entry.
/// </summary>
public sealed class TournamentEditService
{
  private const int MaxNameLength = 32;
  private const int MaxStadiums = 32;
  private static readonly Regex UsernameRegex = new("^[a-z0-9_.-]+$", RegexOptions.Compiled);
  private static readonly Regex DisplayNameRegex = new("^[A-Za-z0-9 _.-]+$", RegexOptions.Compiled);

  private readonly TournamentDbAccess _db;
  private readonly TournamentQueryService _queryService;
  private readonly RoundProgressionService _roundProgression;
  private readonly ILogger<TournamentEditService> _logger;

  public TournamentEditService(
      TournamentDbAccess db,
      TournamentQueryService queryService,
      RoundProgressionService roundProgression,
      ILogger<TournamentEditService> logger)
  {
    _db = db;
    _queryService = queryService;
    _roundProgression = roundProgression;
    _logger = logger;
  }

  internal static void ValidateStadiumCount(int stadiumCount)
  {
    if (stadiumCount is < 1 or > MaxStadiums)
    {
      throw new ArgumentException($"The number of stadiums must be between 1 and {MaxStadiums}.");
    }
  }

  public async Task<TournamentSnapshot> UpdateTournamentAsync(
      UpdateTournamentRequestPayload request,
      CancellationToken cancellationToken = default)
  {
    if (request.TournamentId <= 0)
    {
      throw new ArgumentException("Tournament ID must be a positive integer.");
    }

    var name = (request.Name ?? string.Empty).Trim();
    if (string.IsNullOrEmpty(name))
    {
      throw new ArgumentException("Tournament name is required.");
    }

    if (name.Length > MaxNameLength)
    {
      throw new ArgumentException($"Tournament name exceeds {MaxNameLength} characters.");
    }

    if (request.SwissRoundsTotal < 0)
    {
      throw new ArgumentException("Swiss rounds cannot be negative.");
    }

    if (request.TopCutSize < 0)
    {
      throw new ArgumentException("Top cut size cannot be negative.");
    }

    if (request.TopCutSize == 1)
    {
      throw new ArgumentException("Top cut size must be zero or at least two.");
    }

    if (request.StadiumCount is { } stadiumCount) ValidateStadiumCount(stadiumCount);

    await using var connection = await _db.OpenConnectionAsync(cancellationToken);
    await using var tx = await TournamentDbAccess.BeginTransactionAsync(connection, cancellationToken);

    try
    {
      string status;
      int currentRound;
      int swissRoundsTotal;
      int topCutSize;
      int includeThirdPlace;

      await using (var selectCmd = new SqliteCommand(
          """
          SELECT status, current_round, swiss_rounds_total, top_cut_size, include_third_place_match
          FROM tournaments
          WHERE id = @tournamentId
          LIMIT 1;
          """,
          connection,
          tx))
      {
        selectCmd.Parameters.AddWithValue("@tournamentId", request.TournamentId);
        await using var reader = await selectCmd.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
          throw new KeyNotFoundException($"Tournament with ID {request.TournamentId} not found.");
        }

        status = reader.GetString(0);
        currentRound = reader.GetInt32(1);
        swissRoundsTotal = reader.GetInt32(2);
        topCutSize = reader.GetInt32(3);
        includeThirdPlace = reader.GetInt32(4);
      }

      if (string.Equals(status, TournamentStatusValues.Completed, StringComparison.OrdinalIgnoreCase))
      {
        throw new InvalidOperationException("A completed tournament cannot be edited.");
      }

      var nextSwiss = request.SwissRoundsTotal;
      var nextTopCut = request.TopCutSize;
      var nextThirdPlace = request.IncludeThirdPlaceMatch;

      var inSwiss = string.Equals(status, TournamentStatusValues.Swiss, StringComparison.OrdinalIgnoreCase);

      if (inSwiss)
      {
        var minSwiss = Math.Max(currentRound, 1);
        if (swissRoundsTotal == 0)
        {
          minSwiss = 0;
        }

        if (nextSwiss < minSwiss)
        {
          throw new ArgumentException(
              $"Swiss rounds cannot be reduced below {minSwiss} (already generated).");
        }

        var activeCount = await CountActivePlayersAsync(connection, tx, request.TournamentId, cancellationToken);
        if (nextTopCut > activeCount)
        {
          throw new ArgumentException(
              $"Top cut size cannot exceed the {activeCount} active player(s) remaining.");
        }
      }
      else
      {
        nextSwiss = swissRoundsTotal;
        nextTopCut = topCutSize;
        nextThirdPlace = includeThirdPlace != 0;
      }

      await using (var updateCmd = new SqliteCommand(
          """
          UPDATE tournaments
          SET name = @name,
              swiss_rounds_total = @swissRounds,
              top_cut_size = @topCutSize,
              include_third_place_match = @includeThirdPlace,
              stadium_count = COALESCE(@stadiumCount, stadium_count)
          WHERE id = @tournamentId;
          """,
          connection,
          tx))
      {
        updateCmd.Parameters.AddWithValue("@name", name);
        updateCmd.Parameters.AddWithValue("@swissRounds", nextSwiss);
        updateCmd.Parameters.AddWithValue("@topCutSize", nextTopCut);
        updateCmd.Parameters.AddWithValue("@includeThirdPlace", nextThirdPlace ? 1 : 0);
        updateCmd.Parameters.AddWithValue("@stadiumCount", (object?)request.StadiumCount ?? DBNull.Value);
        updateCmd.Parameters.AddWithValue("@tournamentId", request.TournamentId);
        await updateCmd.ExecuteNonQueryAsync(cancellationToken);
      }

      await StadiumAssigner.AssignAsync(connection, tx, request.TournamentId, cancellationToken);

      await tx.CommitAsync(cancellationToken);
    }
    catch
    {
      await tx.RollbackAsync(cancellationToken);
      throw;
    }

    _logger.LogInformation("Updated tournament {TournamentId} settings.", request.TournamentId);
    return (await _queryService.GetTournamentAsync(request.TournamentId, cancellationToken))!;
  }

  public async Task<TournamentSnapshot> DropPlayerAsync(
      DropTournamentPlayerRequestPayload request,
      CancellationToken cancellationToken = default)
  {
    if (request.TournamentId <= 0)
    {
      throw new ArgumentException("Tournament ID must be a positive integer.");
    }

    if (request.EntryId <= 0)
    {
      throw new ArgumentException("Entry ID must be a positive integer.");
    }

    await using var connection = await _db.OpenConnectionAsync(cancellationToken);
    await using var tx = await TournamentDbAccess.BeginTransactionAsync(connection, cancellationToken);

    string droppedDisplayName;
    string? byeRecipientName = null;

    try
    {
      var status = await EnsureTournamentEditableAsync(connection, tx, request.TournamentId, cancellationToken);

      int isDropped;
      int playerId;
      await using (var entryCmd = new SqliteCommand(
          """
          SELECT te.is_dropped, te.player_id, COALESCE(tre.display_name, p.display_name)
          FROM tournament_entries te
          JOIN players p ON p.id = te.player_id
          LEFT JOIN tournament_rest_entrants tre ON tre.tournament_entry_id = te.id
          WHERE te.id = @entryId AND te.tournament_id = @tournamentId
          LIMIT 1;
          """,
          connection,
          tx))
      {
        entryCmd.Parameters.AddWithValue("@entryId", request.EntryId);
        entryCmd.Parameters.AddWithValue("@tournamentId", request.TournamentId);
        await using var reader = await entryCmd.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
          throw new KeyNotFoundException(
              $"Player entry {request.EntryId} was not found in tournament {request.TournamentId}.");
        }

        isDropped = reader.GetInt32(0);
        playerId = reader.GetInt32(1);
        droppedDisplayName = reader.GetString(2);
      }

      if (isDropped != 0)
      {
        throw new InvalidOperationException($"{droppedDisplayName} has already dropped.");
      }

      var activeCount = await CountActivePlayersAsync(connection, tx, request.TournamentId, cancellationToken);
      if (activeCount <= 1)
      {
        throw new InvalidOperationException("Cannot drop the last remaining player.");
      }

      byeRecipientName = await ConvertOpenMatchesToByesAsync(
          connection,
          tx,
          request.TournamentId,
          request.EntryId,
          cancellationToken);

      var eliminateOnDrop = string.Equals(
          status,
          TournamentStatusValues.TopCut,
          StringComparison.OrdinalIgnoreCase);

      await using (var dropCmd = new SqliteCommand(
          """
          UPDATE tournament_entries
          SET is_dropped = 1,
              is_eliminated = CASE WHEN @eliminate = 1 THEN 1 ELSE is_eliminated END
          WHERE id = @entryId AND tournament_id = @tournamentId;
          """,
          connection,
          tx))
      {
        dropCmd.Parameters.AddWithValue("@entryId", request.EntryId);
        dropCmd.Parameters.AddWithValue("@tournamentId", request.TournamentId);
        dropCmd.Parameters.AddWithValue("@eliminate", eliminateOnDrop ? 1 : 0);
        await dropCmd.ExecuteNonQueryAsync(cancellationToken);
      }

      await ClampTopCutToActiveFieldAsync(connection, tx, request.TournamentId, cancellationToken);

      await _roundProgression.TryAdvanceIfRoundCompleteAsync(
          connection,
          tx,
          request.TournamentId,
          cancellationToken);

      await tx.CommitAsync(cancellationToken);
      _ = playerId;
    }
    catch
    {
      await tx.RollbackAsync(cancellationToken);
      throw;
    }

    _logger.LogInformation(
        "Dropped entry {EntryId} from tournament {TournamentId}. Bye recipient: {ByeRecipient}",
        request.EntryId,
        request.TournamentId,
        byeRecipientName ?? "(none)");

    return (await _queryService.GetTournamentAsync(request.TournamentId, cancellationToken))!;
  }

  public async Task<TournamentSnapshot> SwapPlayerAsync(
      SwapTournamentPlayerRequestPayload request,
      CancellationToken cancellationToken = default)
  {
    if (request.TournamentId <= 0)
    {
      throw new ArgumentException("Tournament ID must be a positive integer.");
    }

    if (request.EntryId <= 0)
    {
      throw new ArgumentException("Entry ID must be a positive integer.");
    }

    var username = NormalizeAndValidateUsername(request.Username);
    var displayName = NormalizeAndValidateDisplayName(request.DisplayName, username);

    await using var connection = await _db.OpenConnectionAsync(cancellationToken);
    await using var tx = await TournamentDbAccess.BeginTransactionAsync(connection, cancellationToken);

    try
    {
      await EnsureTournamentEditableAsync(connection, tx, request.TournamentId, cancellationToken);

      int currentPlayerId;
      int isDropped;
      await using (var entryCmd = new SqliteCommand(
          """
          SELECT player_id, is_dropped
          FROM tournament_entries
          WHERE id = @entryId AND tournament_id = @tournamentId
          LIMIT 1;
          """,
          connection,
          tx))
      {
        entryCmd.Parameters.AddWithValue("@entryId", request.EntryId);
        entryCmd.Parameters.AddWithValue("@tournamentId", request.TournamentId);
        await using var reader = await entryCmd.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
          throw new KeyNotFoundException(
              $"Player entry {request.EntryId} was not found in tournament {request.TournamentId}.");
        }

        currentPlayerId = reader.GetInt32(0);
        isDropped = reader.GetInt32(1);
      }

      if (isDropped != 0)
      {
        throw new InvalidOperationException("A dropped player cannot be swapped. Use a remaining roster slot.");
      }

      var newPlayerId = await FindOrCreatePlayerAsync(connection, tx, username, displayName, cancellationToken);

      if (newPlayerId == currentPlayerId)
      {
        throw new ArgumentException("That player is already in this roster slot.");
      }

      await using (var dupCmd = new SqliteCommand(
          """
          SELECT id
          FROM tournament_entries
          WHERE tournament_id = @tournamentId AND player_id = @playerId
          LIMIT 1;
          """,
          connection,
          tx))
      {
        dupCmd.Parameters.AddWithValue("@tournamentId", request.TournamentId);
        dupCmd.Parameters.AddWithValue("@playerId", newPlayerId);
        var existing = await dupCmd.ExecuteScalarAsync(cancellationToken);
        if (existing is not null && existing is not DBNull)
        {
          throw new ArgumentException($"Player '{username}' is already registered in this tournament.");
        }
      }

      await PlayerStatistics.KeepFinishedMatchesWithAsync(
          connection, tx, request.EntryId, currentPlayerId, cancellationToken);

      await using (var swapCmd = new SqliteCommand(
          """
          UPDATE tournament_entries
          SET player_id = @playerId
          WHERE id = @entryId AND tournament_id = @tournamentId;
          """,
          connection,
          tx))
      {
        swapCmd.Parameters.AddWithValue("@playerId", newPlayerId);
        swapCmd.Parameters.AddWithValue("@entryId", request.EntryId);
        swapCmd.Parameters.AddWithValue("@tournamentId", request.TournamentId);
        await swapCmd.ExecuteNonQueryAsync(cancellationToken);
      }

      await tx.CommitAsync(cancellationToken);
    }
    catch
    {
      await tx.RollbackAsync(cancellationToken);
      throw;
    }

    _logger.LogInformation(
        "Swapped entry {EntryId} in tournament {TournamentId} to player {Username}.",
        request.EntryId,
        request.TournamentId,
        username);

    return (await _queryService.GetTournamentAsync(request.TournamentId, cancellationToken))!;
  }

  private static async Task<string> EnsureTournamentEditableAsync(
      SqliteConnection connection,
      SqliteTransaction tx,
      long tournamentId,
      CancellationToken cancellationToken)
  {
    await using var cmd = new SqliteCommand(
        "SELECT status FROM tournaments WHERE id = @tournamentId LIMIT 1;",
        connection,
        tx);
    cmd.Parameters.AddWithValue("@tournamentId", tournamentId);
    var statusObj = await cmd.ExecuteScalarAsync(cancellationToken);
    if (statusObj is null || statusObj is DBNull)
    {
      throw new KeyNotFoundException($"Tournament with ID {tournamentId} not found.");
    }

    var status = Convert.ToString(statusObj) ?? string.Empty;
    if (string.Equals(status, TournamentStatusValues.Completed, StringComparison.OrdinalIgnoreCase))
    {
      throw new InvalidOperationException("A completed tournament cannot be edited.");
    }

    return status;
  }

  private static async Task ClampTopCutToActiveFieldAsync(
      SqliteConnection connection,
      SqliteTransaction tx,
      long tournamentId,
      CancellationToken cancellationToken)
  {
    int statusIsSwiss;
    int topCutSize;
    await using (var cmd = new SqliteCommand(
        """
        SELECT
            CASE WHEN status = @swiss THEN 1 ELSE 0 END,
            top_cut_size
        FROM tournaments
        WHERE id = @tournamentId
        LIMIT 1;
        """,
        connection,
        tx))
    {
      cmd.Parameters.AddWithValue("@swiss", TournamentStatusValues.Swiss);
      cmd.Parameters.AddWithValue("@tournamentId", tournamentId);
      await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
      if (!await reader.ReadAsync(cancellationToken))
      {
        return;
      }

      statusIsSwiss = reader.GetInt32(0);
      topCutSize = reader.GetInt32(1);
    }

    if (statusIsSwiss == 0 || topCutSize <= 0)
    {
      return;
    }

    var remaining = await CountActivePlayersAsync(connection, tx, tournamentId, cancellationToken);
    if (remaining >= topCutSize)
    {
      return;
    }

    var nextTopCut = remaining >= 2 ? remaining : 0;
    await using var updateCmd = new SqliteCommand(
        "UPDATE tournaments SET top_cut_size = @topCutSize WHERE id = @tournamentId;",
        connection,
        tx);
    updateCmd.Parameters.AddWithValue("@topCutSize", nextTopCut);
    updateCmd.Parameters.AddWithValue("@tournamentId", tournamentId);
    await updateCmd.ExecuteNonQueryAsync(cancellationToken);
  }

  private static async Task<int> CountActivePlayersAsync(
      SqliteConnection connection,
      SqliteTransaction tx,
      long tournamentId,
      CancellationToken cancellationToken)
  {
    await using var cmd = new SqliteCommand(
        """
        SELECT COUNT(*)
        FROM tournament_entries
        WHERE tournament_id = @tournamentId AND is_dropped = 0;
        """,
        connection,
        tx);
    cmd.Parameters.AddWithValue("@tournamentId", tournamentId);
    var count = await cmd.ExecuteScalarAsync(cancellationToken);
    return Convert.ToInt32(count);
  }

  private static async Task<string?> ConvertOpenMatchesToByesAsync(
      SqliteConnection connection,
      SqliteTransaction tx,
      long tournamentId,
      long droppedEntryId,
      CancellationToken cancellationToken)
  {
    string? byeRecipientName = null;
    var droppedEntryIds = new HashSet<long> { droppedEntryId };

    await using (var droppedCmd = new SqliteCommand(
        "SELECT id FROM tournament_entries WHERE tournament_id = @tournamentId AND is_dropped = 1;",
        connection,
        tx))
    {
      droppedCmd.Parameters.AddWithValue("@tournamentId", tournamentId);
      await using var reader = await droppedCmd.ExecuteReaderAsync(cancellationToken);
      while (await reader.ReadAsync(cancellationToken))
      {
        droppedEntryIds.Add(reader.GetInt64(0));
      }
    }

    var openMatches = new List<(long MatchId, PlannedMatch Match)>();
    await using (var selectCmd = new SqliteCommand(
        """
        SELECT id, stage, round_number, bracket_slot, player1_entry_id, player2_entry_id
        FROM matches
        WHERE tournament_id = @tournamentId
          AND is_completed = 0
          AND (player1_entry_id = @entryId OR player2_entry_id = @entryId);
        """,
        connection,
        tx))
    {
      selectCmd.Parameters.AddWithValue("@tournamentId", tournamentId);
      selectCmd.Parameters.AddWithValue("@entryId", droppedEntryId);
      await using var reader = await selectCmd.ExecuteReaderAsync(cancellationToken);
      while (await reader.ReadAsync(cancellationToken))
      {
        openMatches.Add((
            reader.GetInt64(0),
            new PlannedMatch(
                Stage: reader.GetString(1),
                RoundNumber: reader.GetInt32(2),
                BracketSlot: reader.GetInt32(3),
                Player1EntryId: reader.GetInt64(4),
                Player2EntryId: reader.IsDBNull(5) ? null : reader.GetInt64(5),
                IsBye: false)));
      }
    }

    foreach (var openMatch in openMatches)
    {
      var resolution = AutomaticByeHandler.CollapseDroppedSides(
          new[] { openMatch.Match }, droppedEntryIds);
      if (resolution.Count == 0)
      {
        await MatchWriter.VoidMatchAsync(connection, tx, openMatch.MatchId, cancellationToken);
        continue;
      }

      var bye = resolution[0];
      if (!bye.IsBye || bye.Player2EntryId is not null)
      {
        // The selected match necessarily contains the player being dropped. If the
        // pure rule handler ever returns a live pairing here, fail rather than silently
        // persisting an unexpected result.
        throw new InvalidOperationException("Dropped-match resolution did not produce a bye or void result.");
      }

      await MatchWriter.CompleteMatchAsByeAsync(
          connection,
          tx,
          tournamentId,
          openMatch.MatchId,
          bye.Player1EntryId,
          cancellationToken);

      await using var nameCmd = new SqliteCommand(
          """
          SELECT COALESCE(tre.display_name, p.display_name)
          FROM tournament_entries te
          JOIN players p ON p.id = te.player_id
          LEFT JOIN tournament_rest_entrants tre ON tre.tournament_entry_id = te.id
          WHERE te.id = @entryId
          LIMIT 1;
          """,
          connection,
          tx);
      nameCmd.Parameters.AddWithValue("@entryId", bye.Player1EntryId);
      var nameObj = await nameCmd.ExecuteScalarAsync(cancellationToken);
      byeRecipientName = Convert.ToString(nameObj);
    }

    return byeRecipientName;
  }

  private static async Task<int> FindOrCreatePlayerAsync(
      SqliteConnection connection,
      SqliteTransaction tx,
      string username,
      string displayName,
      CancellationToken cancellationToken)
  {
    await using (var selectCmd = new SqliteCommand(
        "SELECT CASE WHEN is_disabled = 1 THEN -id ELSE id END FROM players WHERE username = @username LIMIT 1;",
        connection,
        tx))
    {
      selectCmd.Parameters.AddWithValue("@username", username);
      var existing = await selectCmd.ExecuteScalarAsync(cancellationToken);
      if (existing is not null && existing is not DBNull)
      {
        var playerId = Convert.ToInt32(existing);
        if (playerId < 0) throw new InvalidOperationException($"Player '{username}' is inactive and cannot be added to a new tournament.");
        await using var updateCmd = new SqliteCommand(
            "UPDATE players SET display_name = @displayName WHERE id = @id;",
            connection,
            tx);
        updateCmd.Parameters.AddWithValue("@displayName", displayName);
        updateCmd.Parameters.AddWithValue("@id", playerId);
        await updateCmd.ExecuteNonQueryAsync(cancellationToken);

        await using var statsCmd = new SqliteCommand(
            "INSERT OR IGNORE INTO player_lifetime_stats (player_id) VALUES (@playerId);",
            connection,
            tx);
        statsCmd.Parameters.AddWithValue("@playerId", playerId);
        await statsCmd.ExecuteNonQueryAsync(cancellationToken);
        return playerId;
      }
    }

    await using var insertCmd = new SqliteCommand(
        """
        INSERT INTO players (username, display_name)
        VALUES (@username, @displayName);
        SELECT last_insert_rowid();
        """,
        connection,
        tx);
    insertCmd.Parameters.AddWithValue("@username", username);
    insertCmd.Parameters.AddWithValue("@displayName", displayName);
    var inserted = await insertCmd.ExecuteScalarAsync(cancellationToken);
    var newId = Convert.ToInt32(inserted);

    await using var ensureStatsCmd = new SqliteCommand(
        "INSERT OR IGNORE INTO player_lifetime_stats (player_id) VALUES (@playerId);",
        connection,
        tx);
    ensureStatsCmd.Parameters.AddWithValue("@playerId", newId);
    await ensureStatsCmd.ExecuteNonQueryAsync(cancellationToken);
    return newId;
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
}
