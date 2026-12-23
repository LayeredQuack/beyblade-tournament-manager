using System.Globalization;
using System.Text.RegularExpressions;
using BeybladeTournamentServer.SocketMessage;
using Microsoft.Data.Sqlite;

namespace BeybladeTournamentServer.Services;

/// <summary>
/// Player directory: list every registered blader (with lifetime records)
/// and update display name, contact info, or profile picture. Username is
/// identity and is not editable here.
/// </summary>
public sealed class PlayerDirectoryService
{
  private const int MaxNameLength = 32;
  private const int MaxContactInfoLength = 500;
  private const int DefaultLimit = 500;
  private const int MaxLimit = 2000;

  private static readonly Regex DisplayNameRegex = new("^[A-Za-z0-9 _.-]+$", RegexOptions.Compiled);
  private static readonly Regex UsernameRegex = new("^[a-z0-9_.-]+$", RegexOptions.Compiled);

  private readonly TournamentDbAccess _db;
  private readonly ProfilePictureStorage _pictures;
  private readonly ILogger<PlayerDirectoryService> _logger;

  public PlayerDirectoryService(
      TournamentDbAccess db,
      ProfilePictureStorage pictures,
      ILogger<PlayerDirectoryService> logger)
  {
    _db = db;
    _pictures = pictures;
    _logger = logger;
  }

  public async Task<PlayersLoadedResponsePayload> GetPlayersAsync(
      GetPlayersRequestPayload? request,
      CancellationToken cancellationToken = default)
  {
    var searchText = (request?.SearchText ?? string.Empty).Trim();
    var likePattern = string.IsNullOrEmpty(searchText) ? null : $"%{EscapeLike(searchText)}%";
    var includeRecords = request?.IncludeRecords ?? true;
    var isDisabled = request?.IsDisabled;
    var offset = request?.Offset is > 0 ? request.Offset.Value : 0;
    var limit = request?.Limit is > 0
        ? Math.Min(request.Limit.Value, MaxLimit)
        : DefaultLimit;

    await using var connection = await _db.OpenConnectionAsync(cancellationToken);

    var totalCount = await CountPlayersAsync(connection, likePattern, isDisabled, cancellationToken);
    var players = await QueryPlayersAsync(
        connection,
        likePattern,
        isDisabled,
        includeRecords,
        limit,
        offset,
        cancellationToken);

    _logger.LogInformation(
        "Loaded {Count} of {Total} players (search={Search})",
        players.Count,
        totalCount,
        string.IsNullOrEmpty(searchText) ? "(all)" : searchText);

    return new PlayersLoadedResponsePayload(
        Players: players,
        TotalCount: totalCount,
        Limit: limit,
        Offset: offset);
  }

  public async Task<PlayerChangedResponsePayload> UpdatePlayerAsync(
      UpdatePlayerRequestPayload request,
      CancellationToken cancellationToken = default)
  {
    if (request.PlayerId <= 0)
    {
      throw new ArgumentException("Player ID must be a positive integer.");
    }

    var displayName = NormalizeAndValidateDisplayName(request.DisplayName);
    var contactInfo = NormalizeContactInfo(request.ContactInfo);
    var pictureUrl = NormalizePictureUrl(request.ProfilePictureUrl);

    await using var connection = await _db.OpenConnectionAsync(cancellationToken);
    await using var tx = await TournamentDbAccess.BeginTransactionAsync(connection, cancellationToken);

    string? previousPictureUrl = null;
    try
    {
      await using (var existsCmd = new SqliteCommand(
          "SELECT profile_picture_url FROM players WHERE id = @id LIMIT 1;",
          connection,
          tx))
      {
        existsCmd.Parameters.AddWithValue("@id", request.PlayerId);
        var existing = await existsCmd.ExecuteScalarAsync(cancellationToken);
        if (existing is null)
        {
          throw new KeyNotFoundException($"Player with ID {request.PlayerId} not found.");
        }

        previousPictureUrl = existing is DBNull ? null : Convert.ToString(existing, CultureInfo.InvariantCulture);
      }

      await using (var updateCmd = new SqliteCommand(
          """
          UPDATE players
          SET display_name = @displayName,
              contact_info = @contactInfo,
              profile_picture_url = @pictureUrl
          WHERE id = @id;
          """,
          connection,
          tx))
      {
        updateCmd.Parameters.AddWithValue("@displayName", displayName);
        updateCmd.Parameters.AddWithValue("@contactInfo", (object?)contactInfo ?? DBNull.Value);
        updateCmd.Parameters.AddWithValue("@pictureUrl", (object?)pictureUrl ?? DBNull.Value);
        updateCmd.Parameters.AddWithValue("@id", request.PlayerId);
        await updateCmd.ExecuteNonQueryAsync(cancellationToken);
      }

      await tx.CommitAsync(cancellationToken);
    }
    catch
    {
      await tx.RollbackAsync(cancellationToken);
      throw;
    }

    if (!string.Equals(previousPictureUrl, pictureUrl, StringComparison.Ordinal))
    {
      _pictures.TryDelete(previousPictureUrl);
    }

    var item = await LoadPlayerByIdAsync(connection, request.PlayerId, includeRecords: true, cancellationToken)
        ?? throw new KeyNotFoundException($"Player with ID {request.PlayerId} not found.");

    _logger.LogInformation(
        "Updated player {PlayerId} display name to {DisplayName}",
        request.PlayerId,
        displayName);

    return new PlayerChangedResponsePayload(item);
  }

  public async Task<PlayerChangedResponsePayload> SetPlayerDisabledAsync(
      SetPlayerDisabledRequestPayload request,
      CancellationToken cancellationToken = default)
  {
    if (request.PlayerId <= 0)
      throw new ArgumentException("Player ID must be a positive integer.");

    await using var connection = await _db.OpenConnectionAsync(cancellationToken);
    await using var command = new SqliteCommand(
        "UPDATE players SET is_disabled = @disabled WHERE id = @id;", connection);
    command.Parameters.AddWithValue("@disabled", request.IsDisabled ? 1 : 0);
    command.Parameters.AddWithValue("@id", request.PlayerId);
    if (await command.ExecuteNonQueryAsync(cancellationToken) == 0)
      throw new KeyNotFoundException($"Player with ID {request.PlayerId} not found.");

    var item = await LoadPlayerByIdAsync(connection, request.PlayerId, includeRecords: true, cancellationToken)
        ?? throw new KeyNotFoundException($"Player with ID {request.PlayerId} not found.");
    _logger.LogInformation("{Action} player {PlayerId}", request.IsDisabled ? "Deactivated" : "Reactivated", request.PlayerId);
    return new PlayerChangedResponsePayload(item);
  }

  public async Task<PlayerChangedResponsePayload> CreatePlayerAsync(
      CreatePlayerRequestPayload request,
      CancellationToken cancellationToken = default)
  {
    var username = NormalizeAndValidateUsername(request.Username);
    var displayName = NormalizeAndValidateDisplayName(
        string.IsNullOrWhiteSpace(request.DisplayName) ? username : request.DisplayName);
    var contactInfo = NormalizeContactInfo(request.ContactInfo);
    // Picture is optional at create. Null stores no photo; add or replace later via update-player.
    var pictureUrl = NormalizePictureUrl(request.ProfilePictureUrl);

    await using var connection = await _db.OpenConnectionAsync(cancellationToken);
    await using var tx = await TournamentDbAccess.BeginTransactionAsync(connection, cancellationToken);

    long playerId;
    try
    {
      await using (var existsCmd = new SqliteCommand(
          "SELECT id FROM players WHERE username = @username LIMIT 1;",
          connection,
          tx))
      {
        existsCmd.Parameters.AddWithValue("@username", username);
        var existing = await existsCmd.ExecuteScalarAsync(cancellationToken);
        if (existing is not null && existing is not DBNull)
        {
          throw new InvalidOperationException($"Username '{username}' is already registered.");
        }
      }

      await using (var insertCmd = new SqliteCommand(
          """
          INSERT INTO players (username, display_name, contact_info, profile_picture_url)
          VALUES (@username, @displayName, @contactInfo, @pictureUrl);
          SELECT last_insert_rowid();
          """,
          connection,
          tx))
      {
        insertCmd.Parameters.AddWithValue("@username", username);
        insertCmd.Parameters.AddWithValue("@displayName", displayName);
        insertCmd.Parameters.AddWithValue("@contactInfo", (object?)contactInfo ?? DBNull.Value);
        insertCmd.Parameters.AddWithValue("@pictureUrl", (object?)pictureUrl ?? DBNull.Value);
        var inserted = await insertCmd.ExecuteScalarAsync(cancellationToken);
        playerId = Convert.ToInt64(inserted, CultureInfo.InvariantCulture);
      }

      await using (var statsCmd = new SqliteCommand(
          "INSERT OR IGNORE INTO player_lifetime_stats (player_id) VALUES (@playerId);",
          connection,
          tx))
      {
        statsCmd.Parameters.AddWithValue("@playerId", playerId);
        await statsCmd.ExecuteNonQueryAsync(cancellationToken);
      }

      await tx.CommitAsync(cancellationToken);
    }
    catch
    {
      await tx.RollbackAsync(cancellationToken);
      throw;
    }

    var item = await LoadPlayerByIdAsync(connection, playerId, includeRecords: true, cancellationToken)
        ?? throw new KeyNotFoundException($"Player with ID {playerId} not found after create.");

    return new PlayerChangedResponsePayload(item);
  }

  private static async Task<int> CountPlayersAsync(
      SqliteConnection connection,
      string? likePattern,
      bool? isDisabled,
      CancellationToken cancellationToken)
  {
    const string sql = """
        SELECT COUNT(*)
        FROM players p
        WHERE (@isDisabled IS NULL OR p.is_disabled = @isDisabled)
          AND (@search IS NULL
            OR p.username LIKE @search ESCAPE '\' COLLATE NOCASE
            OR p.display_name LIKE @search ESCAPE '\' COLLATE NOCASE);
        """;

    await using var cmd = new SqliteCommand(sql, connection);
    cmd.Parameters.AddWithValue("@search", (object?)likePattern ?? DBNull.Value);
    cmd.Parameters.AddWithValue("@isDisabled", isDisabled.HasValue ? (isDisabled.Value ? 1 : 0) : DBNull.Value);
    var result = await cmd.ExecuteScalarAsync(cancellationToken);
    return Convert.ToInt32(result, CultureInfo.InvariantCulture);
  }

  private static async Task<IReadOnlyList<PlayerListItem>> QueryPlayersAsync(
      SqliteConnection connection,
      string? likePattern,
      bool? isDisabled,
      bool includeRecords,
      int limit,
      int offset,
      CancellationToken cancellationToken,
      long? playerId = null)
  {
    const string sql = """
        SELECT
            p.id,
            p.username,
            p.display_name,
            p.contact_info,
            p.profile_picture_url,
            p.created_at,
            p.is_disabled,
            COUNT(DISTINCT te.tournament_id) AS tournaments_played,
            COALESCE(won.tournaments_won, 0) AS tournaments_won,
            COALESCE(pls.wins, 0) AS match_wins,
            COALESCE(pls.losses, 0) AS match_losses,
            COALESCE(pls.byes, 0) AS byes,
            COALESCE(pls.points_given, 0) AS points_given,
            COALESCE(pls.points_received, 0) AS points_received
        FROM players p
        LEFT JOIN tournament_entries te ON te.player_id = p.id
        LEFT JOIN player_lifetime_stats pls ON pls.player_id = p.id
        LEFT JOIN (
            SELECT te_w.player_id AS player_id, COUNT(*) AS tournaments_won
            FROM tournament_entries te_w
            JOIN tournaments t_w ON t_w.id = te_w.tournament_id
            WHERE t_w.status = @completedStatus
              AND te_w.is_dropped = 0
              AND (
                EXISTS (
                    SELECT 1
                    FROM matches m_f
                    WHERE m_f.tournament_id = t_w.id
                      AND m_f.stage = @finalStage
                      AND m_f.is_completed = 1
                      AND m_f.winner_entry_id = te_w.id
                )
                OR (
                    NOT EXISTS (
                        SELECT 1
                        FROM matches m_any
                        WHERE m_any.tournament_id = t_w.id
                          AND m_any.stage != @swissStage
                    )
                    AND te_w.wins = (
                        SELECT MAX(te_max.wins)
                        FROM tournament_entries te_max
                        WHERE te_max.tournament_id = t_w.id
                          AND te_max.is_dropped = 0
                    )
                )
              )
            GROUP BY te_w.player_id
        ) won ON won.player_id = p.id
        WHERE (@playerId IS NULL OR p.id = @playerId)
          AND (@isDisabled IS NULL OR p.is_disabled = @isDisabled)
          AND (@search IS NULL
            OR p.username LIKE @search ESCAPE '\' COLLATE NOCASE
            OR p.display_name LIKE @search ESCAPE '\' COLLATE NOCASE)
        GROUP BY p.id
        ORDER BY p.username COLLATE NOCASE ASC
        LIMIT @limit OFFSET @offset;
        """;

    var players = new List<PlayerListItem>();
    await using var cmd = new SqliteCommand(sql, connection);
    cmd.Parameters.AddWithValue("@search", (object?)likePattern ?? DBNull.Value);
    cmd.Parameters.AddWithValue("@playerId", (object?)playerId ?? DBNull.Value);
    cmd.Parameters.AddWithValue("@isDisabled", isDisabled.HasValue ? (isDisabled.Value ? 1 : 0) : DBNull.Value);
    cmd.Parameters.AddWithValue("@limit", limit);
    cmd.Parameters.AddWithValue("@offset", offset);
    cmd.Parameters.AddWithValue("@completedStatus", TournamentStatusValues.Completed);
    cmd.Parameters.AddWithValue("@finalStage", MatchStageValues.Final);
    cmd.Parameters.AddWithValue("@swissStage", MatchStageValues.Swiss);

    await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
    while (await reader.ReadAsync(cancellationToken))
    {
      players.Add(ReadPlayerListItem(reader, includeRecords));
    }

    return players;
  }

  private static async Task<PlayerListItem?> LoadPlayerByIdAsync(
      SqliteConnection connection,
      long playerId,
      bool includeRecords,
      CancellationToken cancellationToken)
  {
    var list = await QueryPlayersAsync(
        connection,
        likePattern: null,
        isDisabled: null,
        includeRecords,
        limit: 1,
        offset: 0,
        cancellationToken,
        playerId);

    return list.FirstOrDefault();
  }

  private static PlayerListItem ReadPlayerListItem(SqliteDataReader reader, bool includeRecords)
  {
    var contactInfoOrdinal = reader.GetOrdinal("contact_info");
    string? contactInfo = reader.IsDBNull(contactInfoOrdinal) ? null : reader.GetString(contactInfoOrdinal);
    var pictureOrdinal = reader.GetOrdinal("profile_picture_url");
    string? pictureUrl = reader.IsDBNull(pictureOrdinal) ? null : reader.GetString(pictureOrdinal);

    var profile = new PlayerProfile(
        Id: reader.GetInt64(reader.GetOrdinal("id")),
        Username: reader.GetString(reader.GetOrdinal("username")),
        DisplayName: reader.GetString(reader.GetOrdinal("display_name")),
        ContactInfo: contactInfo,
        ProfilePictureUrl: pictureUrl,
        CreatedAt: ParseCreatedAt(reader.GetString(reader.GetOrdinal("created_at"))),
        IsDisabled: reader.GetInt32(reader.GetOrdinal("is_disabled")) != 0);

    var record = includeRecords
        ? new PlayerRecord(
            TournamentsPlayed: reader.GetInt32(reader.GetOrdinal("tournaments_played")),
            TournamentsWon: reader.GetInt32(reader.GetOrdinal("tournaments_won")),
            MatchWins: reader.GetInt32(reader.GetOrdinal("match_wins")),
            MatchLosses: reader.GetInt32(reader.GetOrdinal("match_losses")),
            Byes: reader.GetInt32(reader.GetOrdinal("byes")),
            PointsGiven: reader.GetInt32(reader.GetOrdinal("points_given")),
            PointsReceived: reader.GetInt32(reader.GetOrdinal("points_received")))
        : new PlayerRecord(0, 0, 0, 0, 0, 0, 0);

    return new PlayerListItem(profile, record);
  }

  private static DateTimeOffset ParseCreatedAt(string? raw)
  {
    if (string.IsNullOrWhiteSpace(raw))
    {
      return DateTimeOffset.UtcNow;
    }

    if (DateTimeOffset.TryParse(
            raw,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out var dto))
    {
      return dto;
    }

    if (DateTime.TryParse(
            raw,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out var dt))
    {
      return new DateTimeOffset(DateTime.SpecifyKind(dt, DateTimeKind.Utc));
    }

    return DateTimeOffset.UtcNow;
  }

  private static string NormalizeAndValidateUsername(string? rawUsername)
  {
    var username = (rawUsername ?? string.Empty).Trim().ToLowerInvariant();
    if (string.IsNullOrEmpty(username))
    {
      throw new ArgumentException("Username cannot be empty.");
    }

    if (username.Length > MaxNameLength)
    {
      throw new ArgumentException($"Username exceeds {MaxNameLength} characters.");
    }

    if (!UsernameRegex.IsMatch(username))
    {
      throw new ArgumentException(
          "Username may only contain letters, numbers, underscores (_), hyphens (-), or periods (.).");
    }

    return username;
  }

  private static string NormalizeAndValidateDisplayName(string? rawDisplayName)
  {
    var candidate = (rawDisplayName ?? string.Empty).Trim();
    if (string.IsNullOrEmpty(candidate))
    {
      throw new ArgumentException("Display name cannot be empty.");
    }

    if (candidate.Length > MaxNameLength)
    {
      throw new ArgumentException($"Display name exceeds {MaxNameLength} characters.");
    }

    if (!DisplayNameRegex.IsMatch(candidate))
    {
      throw new ArgumentException(
          "Display name may only contain letters, numbers, spaces, underscores (_), hyphens (-), or periods (.).");
    }

    return candidate;
  }

  private static string? NormalizePictureUrl(string? raw) =>
      ProfilePictureStorage.NormalizeStoredUrl(raw);

  private static string? NormalizeContactInfo(string? raw)
  {
    var contactInfo = (raw ?? string.Empty).Trim();
    if (contactInfo.Length > MaxContactInfoLength)
    {
      throw new ArgumentException($"Contact info exceeds {MaxContactInfoLength} characters.");
    }

    return string.IsNullOrEmpty(contactInfo) ? null : contactInfo;
  }

  private static string EscapeLike(string value) =>
      value.Replace("\\", "\\\\", StringComparison.Ordinal)
          .Replace("%", "\\%", StringComparison.Ordinal)
          .Replace("_", "\\_", StringComparison.Ordinal);
}
