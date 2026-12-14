using System.Data;
using BeybladeTournamentServer.Models;
using Microsoft.Data.Sqlite;

namespace BeybladeTournamentServer.Services;

public sealed class TournamentStoreService
{
  private readonly string _connectionString;
  private readonly ILogger<TournamentStoreService> _logger;

  public TournamentStoreService(IConfiguration configuration, ILogger<TournamentStoreService> logger)
  {
    _connectionString = configuration.GetConnectionString("TournamentDb")
        ?? throw new InvalidOperationException("Missing ConnectionStrings:TournamentDb");
    _logger = logger;
  }

  public async Task<CreatedTournamentResult> CreateTournamentAsync(
      StartTournamentMessage request,
      CancellationToken cancellationToken = default)
  {
    if (string.IsNullOrWhiteSpace(request.TournamentName))
    {
      throw new ArgumentException("Tournament name is required.");
    }

    if (request.SwissRounds < 1)
    {
      throw new ArgumentException("Swiss rounds must be at least 1.");
    }

    if (request.Players is null || request.Players.Count < 2)
    {
      throw new ArgumentException("At least 2 players are required.");
    }

    await using var connection = new SqliteConnection(_connectionString);
    await connection.OpenAsync(cancellationToken);

    await using (var pragmaCmd = new SqliteCommand("PRAGMA foreign_keys = ON;", connection))
    {
      await pragmaCmd.ExecuteNonQueryAsync(cancellationToken);
    }

    await using var tx = (SqliteTransaction)await connection.BeginTransactionAsync(
        IsolationLevel.ReadCommitted,
        cancellationToken);

    try
    {
      var playerIds = new List<int>(request.Players.Count);

      foreach (var draft in request.Players)
      {
        var username = draft.Username.Trim().ToLowerInvariant();
        var displayName = string.IsNullOrWhiteSpace(draft.DisplayName)
            ? draft.Username.Trim()
            : draft.DisplayName.Trim();

        if (string.IsNullOrEmpty(username))
        {
          throw new ArgumentException("Each player must have a non-empty username.");
        }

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

            await using var updateCmd = new SqliteCommand(
                "UPDATE players SET display_name = @displayName WHERE id = @id;",
                connection,
                tx);
            updateCmd.Parameters.AddWithValue("@displayName", displayName);
            updateCmd.Parameters.AddWithValue("@id", playerId);
            await updateCmd.ExecuteNonQueryAsync(cancellationToken);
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

        playerIds.Add(playerId);
      }

      int tournamentId;
      await using (var insertTournamentCmd = new SqliteCommand(
          """
                INSERT INTO tournaments (name, status, swiss_rounds_total, current_round, top_cut_size)
                VALUES (@name, 'Swiss', @swissRounds, 1, @topCutSize);
                SELECT last_insert_rowid();
                """,
          connection,
          tx))
      {
        insertTournamentCmd.Parameters.AddWithValue("@name", request.TournamentName.Trim());
        insertTournamentCmd.Parameters.AddWithValue("@swissRounds", request.SwissRounds);
        insertTournamentCmd.Parameters.AddWithValue("@topCutSize", request.TopCutSize);

        var insertedTournamentId = await insertTournamentCmd.ExecuteScalarAsync(cancellationToken);
        tournamentId = Convert.ToInt32(insertedTournamentId);
      }

      foreach (var playerId in playerIds.Distinct())
      {
        await using var insertEntryCmd = new SqliteCommand(
            """
                    INSERT INTO tournament_entries (tournament_id, player_id)
                    VALUES (@tournamentId, @playerId);
                    """,
            connection,
            tx);
        insertEntryCmd.Parameters.AddWithValue("@tournamentId", tournamentId);
        insertEntryCmd.Parameters.AddWithValue("@playerId", playerId);
        await insertEntryCmd.ExecuteNonQueryAsync(cancellationToken);
      }

      await tx.CommitAsync(cancellationToken);

      _logger.LogInformation(
          "Created tournament {TournamentId} ({Name}) with {Count} players in SQLite.",
          tournamentId,
          request.TournamentName.Trim(),
          playerIds.Count);

      return new CreatedTournamentResult(
          tournamentId,
          request.TournamentName.Trim(),
          request.SwissRounds,
          request.TopCutSize,
          playerIds.Count);
    }
    catch
    {
      await tx.RollbackAsync(cancellationToken);
      throw;
    }
  }
}