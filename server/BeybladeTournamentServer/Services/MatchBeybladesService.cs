using BeybladeTournamentServer.SocketMessage;
using Microsoft.Data.Sqlite;

namespace BeybladeTournamentServer.Services;

/// <summary>
/// Persists the Beyblade combo text for one participant in one match.
/// The value is match-specific: a player may use a different combo in each round.
/// </summary>
public sealed class MatchBeybladesService
{
    private const int MaxBeybladesLength = 2000;

    private readonly TournamentDbAccess _db;
    private readonly TournamentQueryService _queryService;

    public MatchBeybladesService(TournamentDbAccess db, TournamentQueryService queryService)
    {
        _db = db;
        _queryService = queryService;
    }

    public async Task<TournamentSnapshot> UpdateAsync(
        UpdateMatchBeybladesRequestPayload request,
        CancellationToken cancellationToken = default)
    {
        if (request.TournamentId <= 0 || request.MatchId <= 0 || request.EntryId <= 0)
            throw new ArgumentException("Tournament, match, and entry IDs must be positive integers.");

        var beyblades = (request.Beyblades ?? string.Empty).Trim();
        if (beyblades.Length > MaxBeybladesLength)
            throw new ArgumentException($"Beyblades text cannot exceed {MaxBeybladesLength} characters.");

        await using var connection = await _db.OpenConnectionAsync(cancellationToken);
        await using var transaction = await TournamentDbAccess.BeginTransactionAsync(connection, cancellationToken);

        long player1EntryId;
        long? player2EntryId;
        await using (var matchCmd = new SqliteCommand(
            "SELECT player1_entry_id, player2_entry_id FROM matches WHERE id = @matchId AND tournament_id = @tournamentId LIMIT 1;",
            connection,
            transaction))
        {
            matchCmd.Parameters.AddWithValue("@matchId", request.MatchId);
            matchCmd.Parameters.AddWithValue("@tournamentId", request.TournamentId);
            await using var reader = await matchCmd.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
                throw new KeyNotFoundException($"Match {request.MatchId} was not found in tournament {request.TournamentId}.");

            player1EntryId = reader.GetInt64(0);
            player2EntryId = reader.IsDBNull(1) ? null : reader.GetInt64(1);
        }

        var columnName = request.EntryId == player1EntryId
            ? "player1_beyblades"
            : request.EntryId == player2EntryId
                ? "player2_beyblades"
                : null;

        if (columnName is null)
            throw new ArgumentException("The selected player is not a participant in this match.");

        // The column name comes only from the fixed allow-list above.
        await using (var updateCmd = new SqliteCommand(
            $"UPDATE matches SET {columnName} = @beyblades WHERE id = @matchId AND tournament_id = @tournamentId;",
            connection,
            transaction))
        {
            updateCmd.Parameters.AddWithValue("@beyblades", beyblades);
            updateCmd.Parameters.AddWithValue("@matchId", request.MatchId);
            updateCmd.Parameters.AddWithValue("@tournamentId", request.TournamentId);
            await updateCmd.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);

        return await _queryService.GetTournamentAsync(request.TournamentId, cancellationToken)
            ?? throw new KeyNotFoundException($"Tournament with ID {request.TournamentId} not found.");
    }
}