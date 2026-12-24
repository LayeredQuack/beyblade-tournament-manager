using System.Text.RegularExpressions;
using System.Security.Cryptography;
using System.Text;
using BeybladeStream.Contracts;
using BeybladeTournamentServer.SocketMessage;
using BeybladeTournamentServer.TournamentLogic;
using Microsoft.Data.Sqlite;

namespace BeybladeTournamentServer.Services;

public sealed class TournamentLifecycleService
{
  private const int MaxNameLength = 32;
  private const int MaxDisplayNameLength = 150;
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

    if (candidate.Length > MaxDisplayNameLength)
    {
      throw new ArgumentException($"Display name '{candidate}' exceeds {MaxDisplayNameLength} characters.");
    }

    if (!DisplayNameRegex.IsMatch(candidate))
    {
      throw new ArgumentException(
          $"Display name '{candidate}' may only contain letters, numbers, spaces, underscores (_), hyphens (-), or periods (.).");
    }

    return candidate;
  }

  public Task<CreatedTournamentResult> CreateTournamentAsync(
      StartTournamentRequestPayload request,
      CancellationToken cancellationToken = default) =>
      CreateTournamentCoreAsync(request, restMetadata: null, cancellationToken);

  public async Task<long?> FindByExternalTournamentIdAsync(
      string externalTournamentId,
      CancellationToken cancellationToken = default)
  {
    await using var connection = await _db.OpenConnectionAsync(cancellationToken);
    await using var command = new SqliteCommand(
        "SELECT id FROM tournaments WHERE external_tournament_id = @externalTournamentId LIMIT 1;",
        connection);
    command.Parameters.AddWithValue("@externalTournamentId", externalTournamentId.Trim());
    var value = await command.ExecuteScalarAsync(cancellationToken);
    return value is null or DBNull ? null : Convert.ToInt64(value);
  }

  public Task<CreatedTournamentResult> CreateTournamentFromRestAsync(
      CreateTournamentRequest request,
      CancellationToken cancellationToken = default)
  {
    ArgumentNullException.ThrowIfNull(request);
    var externalTournamentId = (request.ExternalTournamentId ?? string.Empty).Trim();
    if (externalTournamentId.Length is 0 or > 128)
      throw new ArgumentException("External tournament ID is required and must be 128 characters or fewer.");
    if (request.Players is null || request.Players.Count < 2 || request.Players.Count > 128)
      throw new ArgumentException("REST tournaments require between 2 and 128 players.");

    var seenIdentities = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    var setupPlayers = new List<TournamentSetupPlayer>(request.Players.Count);
    var restEntrants = new List<RestEntrantMetadata>(request.Players.Count);

    foreach (var entrant in request.Players)
    {
      if (entrant is null || string.IsNullOrWhiteSpace(entrant.Username) || string.IsNullOrWhiteSpace(entrant.Platform))
        throw new ArgumentException("Every tournament entrant requires a username and platform.");

      var username = entrant.Username.Trim();
      var platform = entrant.Platform.Trim().ToLowerInvariant();
      if (username.Length > 100 || platform.Length > 50 || (entrant.Combo?.Length ?? 0) > 500)
        throw new ArgumentException("Entrant username, platform, or combo exceeds the supported length.");
      if (!Regex.IsMatch(platform, "^[a-z0-9_.-]+$", RegexOptions.CultureInvariant))
        throw new ArgumentException($"Platform '{platform}' contains unsupported characters.");

      var identity = $"{platform}\0{username}";
      if (!seenIdentities.Add(identity))
        throw new ArgumentException($"Duplicate entrant '{username}' on platform '{platform}'.");

      var playerKey = CreateRestPlayerKey(username, platform);
      var combo = string.IsNullOrWhiteSpace(entrant.Combo) ? null : entrant.Combo.Trim();
      var requestedDisplayName = !string.IsNullOrWhiteSpace(entrant.DisplayName)
          ? entrant.DisplayName.Trim()
          : ExtractBladeDisplayName(combo) ?? $"{username}-{platform}";
      var displayName = SanitizeRestDisplayName(requestedDisplayName);
      setupPlayers.Add(new TournamentSetupPlayer(playerKey, displayName));
      restEntrants.Add(new RestEntrantMetadata(playerKey, username, platform, combo, displayName));
    }

    var startRequest = new StartTournamentRequestPayload(
        Name: request.Name,
        SwissRoundsTotal: 0,
        TopCutSize: setupPlayers.Count,
        Players: setupPlayers,
        IncludeThirdPlaceMatch: request.IncludeThirdPlaceMatch);

    return CreateTournamentCoreAsync(
        startRequest,
        new RestTournamentCreationMetadata(externalTournamentId, restEntrants),
        cancellationToken);
  }

  private async Task<CreatedTournamentResult> CreateTournamentCoreAsync(
      StartTournamentRequestPayload request,
      RestTournamentCreationMetadata? restMetadata,
      CancellationToken cancellationToken)
  {
    var tournamentName = (request.Name ?? string.Empty).Trim();
    if (string.IsNullOrEmpty(tournamentName))
    {
      throw new ArgumentException("Tournament name is required.");
    }

    if (tournamentName.Length > MaxNameLength)
    {
      throw new ArgumentException($"Tournament name exceeds {MaxNameLength} characters.");
    }

    if (request.Players is null || request.Players.Count < 2)
    {
      throw new ArgumentException("At least 2 players are required.");
    }

    TournamentEditService.ValidateStadiumCount(request.StadiumCount);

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
      var restEntrantsByPlayerKey = restMetadata?.Entrants.ToDictionary(
          entrant => entrant.PlayerKey, StringComparer.OrdinalIgnoreCase)
          ?? new Dictionary<string, RestEntrantMetadata>(StringComparer.OrdinalIgnoreCase);
      var restMetadataByPlayerId = new Dictionary<int, RestEntrantMetadata>();

      foreach (var draft in normalizedRequest.Players)
      {
        var username = NormalizeAndValidateUsername(draft.Username);
        var displayName = NormalizeAndValidateDisplayName(draft.DisplayName, username);

        int playerId;

        await using (var selectCmd = new SqliteCommand(
            "SELECT CASE WHEN is_disabled = 1 THEN -id ELSE id END FROM players WHERE username = @username LIMIT 1;",
            connection,
            tx))
        {
          selectCmd.Parameters.AddWithValue("@username", username);
          var existing = await selectCmd.ExecuteScalarAsync(cancellationToken);

          if (existing is not null && existing is not DBNull)
          {
            playerId = Convert.ToInt32(existing);
            if (playerId < 0) throw new InvalidOperationException($"Player '{username}' is inactive and cannot be added to a new tournament.");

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

        if (restEntrantsByPlayerKey.TryGetValue(username, out var restEntrant))
        {
          restMetadataByPlayerId[playerId] = restEntrant;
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
          INSERT INTO tournaments (
              name, status, swiss_rounds_total, current_round, top_cut_size,
              include_third_place_match, should_post_rest_updates, external_tournament_id, stadium_count)
          VALUES (
              @name, @status, @swissRounds, 1, @topCutSize,
              @includeThirdPlaceMatch, @shouldPostRestUpdates, @externalTournamentId, @stadiumCount);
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
        insertTournamentCmd.Parameters.AddWithValue("@shouldPostRestUpdates", restMetadata is null ? 0 : 1);
        insertTournamentCmd.Parameters.AddWithValue(
            "@externalTournamentId", (object?)restMetadata?.ExternalTournamentId ?? DBNull.Value);

        insertTournamentCmd.Parameters.AddWithValue("@stadiumCount", request.StadiumCount);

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

        if (restMetadataByPlayerId.TryGetValue(playerId, out var entrantMetadata))
        {
          await using var metadataCmd = new SqliteCommand(
              """
              INSERT INTO tournament_rest_entrants (
                  tournament_entry_id, external_username, platform, combo, display_name)
              VALUES (@entryId, @username, @platform, @combo, @displayName);
              """,
              connection,
              tx);
          metadataCmd.Parameters.AddWithValue("@entryId", insertedEntryId);
          metadataCmd.Parameters.AddWithValue("@username", entrantMetadata.Username);
          metadataCmd.Parameters.AddWithValue("@platform", entrantMetadata.Platform);
          metadataCmd.Parameters.AddWithValue("@combo", (object?)entrantMetadata.Combo ?? DBNull.Value);
          metadataCmd.Parameters.AddWithValue("@displayName", entrantMetadata.DisplayName);
          await metadataCmd.ExecuteNonQueryAsync(cancellationToken);
        }
      }

      var plannedMatches = GenerateOpeningRound(seededEntries, format.StartMode);
      await MatchWriter.InsertPlannedMatchesAsync(
          connection,
          tx,
          tournamentId,
          plannedMatches,
          cancellationToken);
      await StadiumAssigner.AssignAsync(connection, tx, tournamentId, cancellationToken);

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
          uniquePlayerIds.Count,
          ShouldPostRestUpdates: restMetadata is not null);
    }
    catch
    {
      await tx.RollbackAsync(cancellationToken);
      throw;
    }
  }


  private static string CreateRestPlayerKey(string username, string platform)
  {
    var identity = $"{platform.Trim().ToLowerInvariant()}\0{username.Trim().ToLowerInvariant()}";
    var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity))).ToLowerInvariant();
    return $"rest-{hash[..24]}";
  }

  private static string? ExtractBladeDisplayName(string? combo)
  {
    if (string.IsNullOrWhiteSpace(combo))
      return null;

    var normalized = combo.Trim();
    // Beyblade X combos use Blade + Ratchet (for example, "Wizard Rod 5-70") + Bit.
    // The ratchet token is the reliable boundary because blade names can contain spaces.
    var ratchet = Regex.Match(
        normalized,
        @"(?<![A-Za-z0-9])\d{1,2}-\d{2}(?![A-Za-z0-9])",
        RegexOptions.CultureInvariant);
    var bladeName = ratchet.Success ? normalized[..ratchet.Index] : normalized;
    bladeName = bladeName.Trim().TrimEnd('/', '|', ',', ';', '-', ':').Trim();
    return string.IsNullOrWhiteSpace(bladeName) ? null : bladeName;
  }

  private static string SanitizeRestDisplayName(string value)
  {
    var sanitized = new string(value.Select(character =>
        char.IsAsciiLetterOrDigit(character) || " _.-".Contains(character) ? character : '_').ToArray()).Trim();
    if (string.IsNullOrWhiteSpace(sanitized))
      sanitized = "Unknown Blader";
    return sanitized.Length <= MaxDisplayNameLength
        ? sanitized
        : sanitized[..MaxDisplayNameLength];
  }

  private sealed record RestEntrantMetadata(
      string PlayerKey,
      string Username,
      string Platform,
      string? Combo,
      string DisplayName);

  private sealed record RestTournamentCreationMetadata(
      string ExternalTournamentId,
      IReadOnlyList<RestEntrantMetadata> Entrants);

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