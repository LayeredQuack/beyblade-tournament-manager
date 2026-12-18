using System.Data;
using Microsoft.Data.Sqlite;

namespace BeybladeTournamentServer.Services;

public sealed class TournamentDbAccess
{
  private readonly string _connectionString;

  public TournamentDbAccess(IConfiguration configuration)
  {
    _connectionString = configuration.GetConnectionString("TournamentDb")
        ?? throw new InvalidOperationException("Missing ConnectionStrings:TournamentDb");
  }

  public async Task<SqliteConnection> OpenConnectionAsync(CancellationToken cancellationToken = default)
  {
    var connection = new SqliteConnection(_connectionString);
    await connection.OpenAsync(cancellationToken);

    await using var pragmaCmd = new SqliteCommand("PRAGMA foreign_keys = ON;", connection);
    await pragmaCmd.ExecuteNonQueryAsync(cancellationToken);

    return connection;
  }

  public static Task<SqliteTransaction> BeginTransactionAsync(
      SqliteConnection connection,
      CancellationToken cancellationToken = default) =>
      Task.FromResult(connection.BeginTransaction(IsolationLevel.ReadCommitted));
}