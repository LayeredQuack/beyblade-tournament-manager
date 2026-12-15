using System.Data;
using BeybladeTournamentServer.Models;
using BeybladeTournamentServer.SocketMessage;
using BeybladeTournamentServer.TournamentLogic;
using Microsoft.Data.Sqlite;

namespace BeybladeTournamentServer.Services;

public sealed record ActiveTournamentListItem(
    long Id,
    string Name,
    string Status,
    int CurrentRound,
    int SwissRoundsTotal,
    int TopCutSize,
    bool IncludeThirdPlaceMatch,
    int PlayerCount
);

public sealed class TournamentStoreService
{
    private readonly string _connectionString;
    private readonly ILogger<TournamentStoreService> _logger;
    private readonly TournamentFormatPlanner _formatPlanner;
    private readonly SwissPairingEngine _swissEngine;
    private readonly SingleEliminationBracketEngine _singleEliminationEngine;

    public TournamentStoreService(
        IConfiguration configuration,
        ILogger<TournamentStoreService> logger,
        TournamentFormatPlanner formatPlanner,
        SwissPairingEngine swissEngine,
        SingleEliminationBracketEngine singleEliminationEngine)
    {
        _connectionString = configuration.GetConnectionString("TournamentDb")
            ?? throw new InvalidOperationException("Missing ConnectionStrings:TournamentDb");
        _logger = logger;
        _formatPlanner = formatPlanner;
        _swissEngine = swissEngine;
        _singleEliminationEngine = singleEliminationEngine;
    }

    public async Task<IReadOnlyList<ActiveTournamentListItem>> GetActiveTournamentsAsync(
        CancellationToken cancellationToken = default)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            SELECT
                t.id,
                t.name,
                t.status,
                t.current_round,
                t.swiss_rounds_total,
                t.top_cut_size,
                t.include_third_place_match,
                COUNT(te.id) AS player_count
            FROM tournaments t
            LEFT JOIN tournament_entries te ON te.tournament_id = t.id
            WHERE t.status != @completedStatus
            GROUP BY t.id
            ORDER BY t.id DESC;
            """;

        await using var cmd = new SqliteCommand(sql, connection);
        cmd.Parameters.AddWithValue("@completedStatus", TournamentStatusValues.Completed);

        var results = new List<ActiveTournamentListItem>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);

        while (await reader.ReadAsync(cancellationToken))
        {
            results.Add(new ActiveTournamentListItem(
                Id: reader.GetInt64(0),
                Name: reader.GetString(1),
                Status: reader.GetString(2),
                CurrentRound: reader.GetInt32(3),
                SwissRoundsTotal: reader.GetInt32(4),
                TopCutSize: reader.GetInt32(5),
                IncludeThirdPlaceMatch: reader.GetInt32(6) != 0,
                PlayerCount: reader.GetInt32(7)
            ));
        }

        return results;
    }

    public async Task<CreatedTournamentResult> CreateTournamentAsync(
        StartTournamentMessage request,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.TournamentName))
        {
            throw new ArgumentException("Tournament name is required.");
        }

        if (request.Players is null || request.Players.Count < 2)
        {
            throw new ArgumentException("At least 2 players are required.");
        }

        var playerCount = request.Players.Count;
        var normalizedRequest = request.TopCutSize > playerCount
            ? request with { SwissRounds = 0, TopCutSize = playerCount }
            : request;

        var format = _formatPlanner.CreateFormat(normalizedRequest);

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
            var uniquePlayerIds = new List<int>(normalizedRequest.Players.Count);
            var seenPlayerIds = new HashSet<int>();

            foreach (var draft in normalizedRequest.Players)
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
                insertTournamentCmd.Parameters.AddWithValue("@name", normalizedRequest.TournamentName.Trim());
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
                await using var insertEntryCmd = new SqliteCommand(
                    """
                    INSERT INTO tournament_entries (tournament_id, player_id, seed)
                    VALUES (@tournamentId, @playerId, @seed);
                    SELECT last_insert_rowid();
                    """,
                    connection,
                    tx);
                insertEntryCmd.Parameters.AddWithValue("@tournamentId", tournamentId);
                insertEntryCmd.Parameters.AddWithValue("@playerId", uniquePlayerIds[i]);
                insertEntryCmd.Parameters.AddWithValue("@seed", seed);

                var insertedEntryId = await insertEntryCmd.ExecuteScalarAsync(cancellationToken);
                seededEntries.Add((Convert.ToInt64(insertedEntryId), seed));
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
                normalizedRequest.TournamentName.Trim(),
                uniquePlayerIds.Count);

            return new CreatedTournamentResult(
                Convert.ToInt32(tournamentId),
                normalizedRequest.TournamentName.Trim(),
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