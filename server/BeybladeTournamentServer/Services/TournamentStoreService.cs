using System.Data;
using BeybladeTournamentServer.SocketMessage;
using BeybladeTournamentServer.TournamentLogic;
using Microsoft.Data.Sqlite;

namespace BeybladeTournamentServer.Services;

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

    public async Task<IReadOnlyList<TournamentSnapshot>> GetActiveTournamentsAsync(
        CancellationToken cancellationToken = default)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            SELECT id
            FROM tournaments
            WHERE status != @completedStatus
            ORDER BY id DESC;
            """;

        var tournamentIds = new List<long>();
        await using (var cmd = new SqliteCommand(sql, connection))
        {
            cmd.Parameters.AddWithValue("@completedStatus", TournamentStatusValues.Completed);
            await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                tournamentIds.Add(reader.GetInt64(0));
            }
        }

        var snapshots = new List<TournamentSnapshot>(tournamentIds.Count);
        foreach (var id in tournamentIds)
        {
            var snapshot = await GetTournamentAsync(id, cancellationToken);
            if (snapshot is not null)
            {
                snapshots.Add(snapshot);
            }
        }

        return snapshots;
    }

    public async Task<TournamentSnapshot?> GetTournamentAsync(
        long tournamentId,
        CancellationToken cancellationToken = default)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        const string tournamentSql = """
            SELECT
                t.id,
                t.name,
                t.status,
                t.swiss_rounds_total,
                t.current_round,
                t.top_cut_size,
                COUNT(te.id) AS player_count
            FROM tournaments t
            LEFT JOIN tournament_entries te ON te.tournament_id = t.id
            WHERE t.id = @tournamentId
            GROUP BY t.id;
            """;

        TournamentSummary? summary = null;
        await using (var cmd = new SqliteCommand(tournamentSql, connection))
        {
            cmd.Parameters.AddWithValue("@tournamentId", tournamentId);
            await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
            if (await reader.ReadAsync(cancellationToken))
            {
                summary = new TournamentSummary(
                    Id: reader.GetInt64(0),
                    Name: reader.GetString(1),
                    Status: reader.GetString(2),
                    SwissRoundsTotal: reader.GetInt32(3),
                    CurrentRound: reader.GetInt32(4),
                    TopCutSize: reader.GetInt32(5),
                    PlayerCount: reader.GetInt32(6),
                    CreatedAt: DateTimeOffset.UtcNow,
                    CompletedAt: null
                );
            }
        }

        if (summary is null)
        {
            throw new KeyNotFoundException($"Tournament with ID {tournamentId} not found.");
        }

        const string entriesSql = """
            SELECT
                te.id,
                te.player_id,
                p.username,
                p.display_name,
                te.seed,
                te.is_eliminated,
                te.wins,
                te.losses,
                te.byes,
                te.points_given,
                te.points_received,
                te.three_point_finishes,
                te.two_point_finishes,
                te.one_point_finishes
            FROM tournament_entries te
            JOIN players p ON te.player_id = p.id
            WHERE te.tournament_id = @tournamentId
            ORDER BY
                CASE WHEN te.is_eliminated = 0 THEN 0 ELSE 1 END,
                te.wins DESC,
                te.three_point_finishes DESC,
                te.two_point_finishes DESC,
                te.one_point_finishes DESC,
                (te.points_given - te.points_received) DESC,
                te.points_given DESC,
                te.seed ASC;
            """;

        var players = new List<TournamentPlayer>();
        var standings = new List<TournamentStanding>();
        var playersByEntryId = new Dictionary<long, TournamentPlayer>();

        await using (var entriesCmd = new SqliteCommand(entriesSql, connection))
        {
            entriesCmd.Parameters.AddWithValue("@tournamentId", tournamentId);
            await using var reader2 = await entriesCmd.ExecuteReaderAsync(cancellationToken);

            var rank = 0;
            while (await reader2.ReadAsync(cancellationToken))
            {
                rank++;
                var entryId = reader2.GetInt64(0);
                var playerId = reader2.GetInt64(1);
                var username = reader2.GetString(2);
                var displayName = reader2.GetString(3);
                var seed = reader2.GetInt32(4);
                var isEliminated = reader2.GetInt32(5) != 0;
                var wins = reader2.GetInt32(6);
                var losses = reader2.GetInt32(7);
                var byes = reader2.GetInt32(8);
                var pointsGiven = reader2.GetInt32(9);
                var pointsReceived = reader2.GetInt32(10);
                var threePointFinishes = reader2.GetInt32(11);
                var twoPointFinishes = reader2.GetInt32(12);
                var onePointFinishes = reader2.GetInt32(13);

                var player = new TournamentPlayer(
                    EntryId: entryId,
                    PlayerId: playerId,
                    Username: username,
                    DisplayName: displayName,
                    ProfilePictureUrl: null,
                    Seed: seed,
                    IsEliminated: isEliminated
                );

                players.Add(player);
                playersByEntryId[entryId] = player;

                standings.Add(new TournamentStanding(
                    Rank: rank,
                    Player: player,
                    Wins: wins,
                    Losses: losses,
                    Byes: byes,
                    PointsGiven: pointsGiven,
                    PointsReceived: pointsReceived,
                    PointDifferential: pointsGiven - pointsReceived,
                    ThreePointFinishes: threePointFinishes,
                    TwoPointFinishes: twoPointFinishes,
                    OnePointFinishes: onePointFinishes
                ));
            }
        }

        const string matchesSql = """
            SELECT
                m.id,
                m.tournament_id,
                m.stage,
                m.round_number,
                m.bracket_slot,
                m.player1_entry_id,
                m.player2_entry_id,
                m.winner_entry_id,
                m.player1_points,
                m.player2_points,
                m.is_completed,
                m.completed_at
            FROM matches m
            WHERE m.tournament_id = @tournamentId
            ORDER BY m.round_number, m.bracket_slot, m.id;
            """;

        var matches = new List<TournamentMatch>();
        await using (var matchesCmd = new SqliteCommand(matchesSql, connection))
        {
            matchesCmd.Parameters.AddWithValue("@tournamentId", tournamentId);
            await using var matchReader = await matchesCmd.ExecuteReaderAsync(cancellationToken);

            while (await matchReader.ReadAsync(cancellationToken))
            {
                var id = matchReader.GetInt64(0);
                var tournamentIdVal = matchReader.GetInt64(1);
                var stage = matchReader.GetString(2);
                var roundNumber = matchReader.GetInt32(3);
                var bracketSlot = matchReader.GetInt32(4);
                var player1EntryId = matchReader.GetInt64(5);
                var player2EntryId = matchReader.IsDBNull(6) ? (long?)null : matchReader.GetInt64(6);
                var winnerEntryId = matchReader.IsDBNull(7) ? (long?)null : matchReader.GetInt64(7);
                var player1Points = matchReader.IsDBNull(8) ? (int?)null : matchReader.GetInt32(8);
                var player2Points = matchReader.IsDBNull(9) ? (int?)null : matchReader.GetInt32(9);
                var isCompleted = matchReader.GetInt32(10) != 0;
                DateTimeOffset? completedAt = null;
                if (!matchReader.IsDBNull(11) && DateTimeOffset.TryParse(matchReader.GetString(11), out var parsedCompleted))
                {
                    completedAt = parsedCompleted;
                }

                if (!playersByEntryId.TryGetValue(player1EntryId, out var p1))
                {
                    continue;
                }

                TournamentPlayer? p2 = null;
                if (player2EntryId.HasValue && playersByEntryId.TryGetValue(player2EntryId.Value, out var foundP2))
                {
                    p2 = foundP2;
                }

                var isBye = p2 is null;

                matches.Add(new TournamentMatch(
                    Id: id,
                    TournamentId: tournamentIdVal,
                    Stage: stage,
                    RoundNumber: roundNumber,
                    BracketSlot: bracketSlot,
                    Player1: p1,
                    Player2: p2,
                    WinnerEntryId: winnerEntryId,
                    Player1Points: player1Points,
                    Player2Points: player2Points,
                    IsBye: isBye,
                    IsCompleted: isCompleted,
                    CompletedAt: completedAt
                ));
            }
        }

        return new TournamentSnapshot(
            Tournament: summary,
            Players: players,
            Standings: standings,
            Matches: matches
        );
    }

    public async Task<CreatedTournamentResult> CreateTournamentAsync(
        StartTournamentRequestPayload request,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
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
                insertTournamentCmd.Parameters.AddWithValue("@name", normalizedRequest.Name.Trim());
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
                normalizedRequest.Name.Trim(),
                uniquePlayerIds.Count);

            return new CreatedTournamentResult(
                Convert.ToInt32(tournamentId),
                normalizedRequest.Name.Trim(),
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

    public async Task<TournamentSnapshot> RecordMatchResultAsync(
        RecordMatchResultRequestPayload request,
        CancellationToken cancellationToken = default)
    {
        if (request.TournamentId <= 0)
        {
            throw new ArgumentException("Tournament ID must be a positive integer.");
        }

        if (request.MatchId <= 0)
        {
            throw new ArgumentException("Match ID must be a positive integer.");
        }

        if (request.Player1Points < 0 || request.Player2Points < 0)
        {
            throw new ArgumentException("Player points cannot be negative.");
        }

        if (request.Player1Points == request.Player2Points)
        {
            throw new ArgumentException("Match points cannot be tied.");
        }

        if (request.Player1ThreePointFinishes < 0 ||
            request.Player1TwoPointFinishes < 0 ||
            request.Player1OnePointFinishes < 0 ||
            request.Player2ThreePointFinishes < 0 ||
            request.Player2TwoPointFinishes < 0 ||
            request.Player2OnePointFinishes < 0)
        {
            throw new ArgumentException("Finish counts cannot be negative.");
        }

        var p1FinishTotal =
            request.Player1ThreePointFinishes * 3 +
            request.Player1TwoPointFinishes * 2 +
            request.Player1OnePointFinishes;

        if (p1FinishTotal > 0 && p1FinishTotal != request.Player1Points)
        {
            throw new ArgumentException(
                $"Player 1 finish points ({p1FinishTotal}) do not match Player 1 points ({request.Player1Points}).");
        }

        var p2FinishTotal =
            request.Player2ThreePointFinishes * 3 +
            request.Player2TwoPointFinishes * 2 +
            request.Player2OnePointFinishes;

        if (p2FinishTotal > 0 && p2FinishTotal != request.Player2Points)
        {
            throw new ArgumentException(
                $"Player 2 finish points ({p2FinishTotal}) do not match Player 2 points ({request.Player2Points}).");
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
            long player1EntryId;
            long? player2EntryId;
            string stage;

            await using (var selectMatchCmd = new SqliteCommand(
                """
                SELECT player1_entry_id, player2_entry_id, stage
                FROM matches
                WHERE id = @matchId AND tournament_id = @tournamentId
                LIMIT 1;
                """,
                connection,
                tx))
            {
                selectMatchCmd.Parameters.AddWithValue("@matchId", request.MatchId);
                selectMatchCmd.Parameters.AddWithValue("@tournamentId", request.TournamentId);

                await using var reader = await selectMatchCmd.ExecuteReaderAsync(cancellationToken);
                if (!await reader.ReadAsync(cancellationToken))
                {
                    throw new KeyNotFoundException(
                        $"Match {request.MatchId} in tournament {request.TournamentId} not found.");
                }

                player1EntryId = reader.GetInt64(0);
                player2EntryId = reader.IsDBNull(1) ? (long?)null : reader.GetInt64(1);
                stage = reader.GetString(2);
            }

            if (!player2EntryId.HasValue)
            {
                throw new InvalidOperationException("Cannot record a score result for a BYE match.");
            }

            var p2Id = player2EntryId.Value;
            var p1Won = request.Player1Points > request.Player2Points;
            var winnerEntryId = p1Won ? player1EntryId : p2Id;
            var loserEntryId = p1Won ? p2Id : player1EntryId;
            var completedAt = DateTimeOffset.UtcNow.ToString("o");

            await using (var updateMatchCmd = new SqliteCommand(
                """
                UPDATE matches
                SET player1_points = @p1Points,
                    player2_points = @p2Points,
                    winner_entry_id = @winnerEntryId,
                    is_completed = 1,
                    completed_at = @completedAt
                WHERE id = @matchId AND tournament_id = @tournamentId;
                """,
                connection,
                tx))
            {
                updateMatchCmd.Parameters.AddWithValue("@p1Points", request.Player1Points);
                updateMatchCmd.Parameters.AddWithValue("@p2Points", request.Player2Points);
                updateMatchCmd.Parameters.AddWithValue("@winnerEntryId", winnerEntryId);
                updateMatchCmd.Parameters.AddWithValue("@completedAt", completedAt);
                updateMatchCmd.Parameters.AddWithValue("@matchId", request.MatchId);
                updateMatchCmd.Parameters.AddWithValue("@tournamentId", request.TournamentId);
                await updateMatchCmd.ExecuteNonQueryAsync(cancellationToken);
            }

            var isKnockout = !string.Equals(stage, MatchStageValues.Swiss, StringComparison.OrdinalIgnoreCase);

            await using (var updatePlayer1Cmd = new SqliteCommand(
                """
                UPDATE tournament_entries
                SET wins = wins + @winDelta,
                    losses = losses + @lossDelta,
                    points_given = points_given + @pointsGiven,
                    points_received = points_received + @pointsReceived,
                    three_point_finishes = three_point_finishes + @threeFinishes,
                    two_point_finishes = two_point_finishes + @twoFinishes,
                    one_point_finishes = one_point_finishes + @oneFinishes,
                    is_eliminated = CASE WHEN @eliminate = 1 THEN 1 ELSE is_eliminated END
                WHERE id = @entryId AND tournament_id = @tournamentId;
                """,
                connection,
                tx))
            {
                updatePlayer1Cmd.Parameters.AddWithValue("@winDelta", p1Won ? 1 : 0);
                updatePlayer1Cmd.Parameters.AddWithValue("@lossDelta", p1Won ? 0 : 1);
                updatePlayer1Cmd.Parameters.AddWithValue("@pointsGiven", request.Player1Points);
                updatePlayer1Cmd.Parameters.AddWithValue("@pointsReceived", request.Player2Points);
                updatePlayer1Cmd.Parameters.AddWithValue("@threeFinishes", request.Player1ThreePointFinishes);
                updatePlayer1Cmd.Parameters.AddWithValue("@twoFinishes", request.Player1TwoPointFinishes);
                updatePlayer1Cmd.Parameters.AddWithValue("@oneFinishes", request.Player1OnePointFinishes);
                updatePlayer1Cmd.Parameters.AddWithValue("@eliminate", !p1Won && isKnockout ? 1 : 0);
                updatePlayer1Cmd.Parameters.AddWithValue("@entryId", player1EntryId);
                updatePlayer1Cmd.Parameters.AddWithValue("@tournamentId", request.TournamentId);
                await updatePlayer1Cmd.ExecuteNonQueryAsync(cancellationToken);
            }

            await using (var updatePlayer2Cmd = new SqliteCommand(
                """
                UPDATE tournament_entries
                SET wins = wins + @winDelta,
                    losses = losses + @lossDelta,
                    points_given = points_given + @pointsGiven,
                    points_received = points_received + @pointsReceived,
                    three_point_finishes = three_point_finishes + @threeFinishes,
                    two_point_finishes = two_point_finishes + @twoFinishes,
                    one_point_finishes = one_point_finishes + @oneFinishes,
                    is_eliminated = CASE WHEN @eliminate = 1 THEN 1 ELSE is_eliminated END
                WHERE id = @entryId AND tournament_id = @tournamentId;
                """,
                connection,
                tx))
            {
                updatePlayer2Cmd.Parameters.AddWithValue("@winDelta", p1Won ? 0 : 1);
                updatePlayer2Cmd.Parameters.AddWithValue("@lossDelta", p1Won ? 1 : 0);
                updatePlayer2Cmd.Parameters.AddWithValue("@pointsGiven", request.Player2Points);
                updatePlayer2Cmd.Parameters.AddWithValue("@pointsReceived", request.Player1Points);
                updatePlayer2Cmd.Parameters.AddWithValue("@threeFinishes", request.Player2ThreePointFinishes);
                updatePlayer2Cmd.Parameters.AddWithValue("@twoFinishes", request.Player2TwoPointFinishes);
                updatePlayer2Cmd.Parameters.AddWithValue("@oneFinishes", request.Player2OnePointFinishes);
                updatePlayer2Cmd.Parameters.AddWithValue("@eliminate", p1Won && isKnockout ? 1 : 0);
                updatePlayer2Cmd.Parameters.AddWithValue("@entryId", p2Id);
                updatePlayer2Cmd.Parameters.AddWithValue("@tournamentId", request.TournamentId);
                await updatePlayer2Cmd.ExecuteNonQueryAsync(cancellationToken);
            }

            await tx.CommitAsync(cancellationToken);

            _logger.LogInformation(
                "Recorded match {MatchId} result for tournament {TournamentId}: {P1}-{P2}, winner entry {WinnerEntryId}.",
                request.MatchId,
                request.TournamentId,
                request.Player1Points,
                request.Player2Points,
                winnerEntryId);
        }
        catch
        {
            await tx.RollbackAsync(cancellationToken);
            throw;
        }

        var snapshot = await GetTournamentAsync(request.TournamentId, cancellationToken);
        return snapshot ?? throw new KeyNotFoundException($"Tournament with ID {request.TournamentId} not found.");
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