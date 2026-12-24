using System.Text.Json;
using BeybladeStream.Contracts;
using BeybladeTournamentServer.Data;
using BeybladeTournamentServer.Integration;
using BeybladeTournamentServer.Services;
using BeybladeTournamentServer.SocketMessage;
using BeybladeTournamentServer.TournamentLogic;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Xunit;

namespace BeybladeTournamentServer.Tests;

public sealed class TournamentRestIntegrationTests
{
    [Fact]
    public async Task RestCreatedTournament_SetsRestFlagAndPreservesExternalEntrantIdentity()
    {
        await using var fixture = await RestTournamentFixture.CreateAsync();

        var created = await fixture.Lifecycle.CreateTournamentFromRestAsync(new CreateTournamentRequest(
            ExternalTournamentId: "quackstudio-event-001",
            Name: "Stream Top Cut",
            Players:
            [
                new TournamentEntrant("BladeFan", "twitch", "Wizard Rod 5-70 Ball"),
                new TournamentEntrant("SpinMaster", "youtube", "Dran Sword 3-60 F")
            ]));

        var snapshot = await fixture.Query.GetTournamentAsync(created.TournamentId);

        Assert.True(created.ShouldPostRestUpdates);
        Assert.NotNull(snapshot);
        Assert.True(snapshot.Tournament.ShouldPostRestUpdates);
        Assert.Equal(0, snapshot.Tournament.SwissRoundsTotal);
        Assert.Equal(2, snapshot.Tournament.TopCutSize);
        Assert.Collection(
            snapshot.Players.OrderBy(player => player.ExternalUsername),
            player =>
            {
                Assert.Equal("BladeFan", player.ExternalUsername);
                Assert.Equal("twitch", player.Platform);
                Assert.Equal("Wizard Rod 5-70 Ball", player.Combo);
                Assert.Equal("Wizard Rod", player.DisplayName);
            },
            player =>
            {
                Assert.Equal("SpinMaster", player.ExternalUsername);
                Assert.Equal("youtube", player.Platform);
                Assert.Equal("Dran Sword 3-60 F", player.Combo);
                Assert.Equal("Dran Sword", player.DisplayName);
            });
    }


    [Fact]
    public async Task RestCreatedTournament_KeepsDisplayNameSnapshotWhenSameUserSubmitsAnotherCombo()
    {
        await using var fixture = await RestTournamentFixture.CreateAsync();

        var first = await fixture.Lifecycle.CreateTournamentFromRestAsync(new CreateTournamentRequest(
            "display-snapshot-one",
            "First Event",
            [
                new TournamentEntrant("BladeFan", "twitch", "Wizard Rod 5-70 Ball"),
                new TournamentEntrant("OtherFan", "youtube", "Dran Sword 3-60 F")
            ]));
        var second = await fixture.Lifecycle.CreateTournamentFromRestAsync(new CreateTournamentRequest(
            "display-snapshot-two",
            "Second Event",
            [
                new TournamentEntrant("BladeFan", "twitch", "Phoenix Wing 9-60 Ball"),
                new TournamentEntrant("OtherFan2", "youtube", "Cobalt Dragoon 5-60 Elevate")
            ]));

        var firstSnapshot = await fixture.Query.GetTournamentAsync(first.TournamentId);
        var secondSnapshot = await fixture.Query.GetTournamentAsync(second.TournamentId);

        Assert.NotNull(firstSnapshot);
        Assert.NotNull(secondSnapshot);
        Assert.Equal("Wizard Rod", Assert.Single(firstSnapshot.Players.Where(player => player.ExternalUsername == "BladeFan")).DisplayName);
        Assert.Equal("Phoenix Wing", Assert.Single(secondSnapshot.Players.Where(player => player.ExternalUsername == "BladeFan")).DisplayName);
    }

    [Fact]
    public async Task ManuallyCreatedTournament_DoesNotPostRestUpdates()
    {
        await using var fixture = await RestTournamentFixture.CreateAsync();

        var created = await fixture.Lifecycle.CreateTournamentAsync(new BeybladeTournamentServer.SocketMessage.StartTournamentRequestPayload(
            Name: "Manual Event",
            SwissRoundsTotal: 1,
            TopCutSize: 2,
            Players:
            [
                new BeybladeTournamentServer.SocketMessage.TournamentSetupPlayer("manual_one", "Manual One"),
                new BeybladeTournamentServer.SocketMessage.TournamentSetupPlayer("manual_two", "Manual Two")
            ]));

        var snapshot = await fixture.Query.GetTournamentAsync(created.TournamentId);

        Assert.False(created.ShouldPostRestUpdates);
        Assert.NotNull(snapshot);
        Assert.False(snapshot.Tournament.ShouldPostRestUpdates);
    }

    [Fact]
    public async Task RestLinkedRoundResult_CannotBeCorrectedAfterRewardNotificationIsQueued()
    {
        await using var fixture = await RestTournamentFixture.CreateAsync();
        var created = await fixture.Lifecycle.CreateTournamentFromRestAsync(new CreateTournamentRequest(
            "rest-correction-test",
            "Correction Test",
            [
                new TournamentEntrant("BladeFan", "twitch"),
                new TournamentEntrant("SpinMaster", "youtube")
            ]));
        var initial = await fixture.Query.GetTournamentAsync(created.TournamentId);
        Assert.NotNull(initial);
        var finalMatch = Assert.Single(initial.Matches);

        var completed = await fixture.MatchResults.RecordMatchResultAsync(new RecordMatchResultRequestPayload(
            created.TournamentId,
            finalMatch.Id,
            Player1Points: 3,
            Player2Points: 0,
            Player1ThreePointFinishes: 1));
        await fixture.Outbox.QueueSnapshotAsync(completed);

        await using (var connection = await fixture.Db.OpenConnectionAsync())
        await using (var command = new SqliteCommand(
            "SELECT payload_json FROM rest_notification_outbox WHERE endpoint_path = '/roundWinners' LIMIT 1;",
            connection))
        {
            var payloadJson = Assert.IsType<string>(await command.ExecuteScalarAsync());
            var payload = JsonSerializer.Deserialize<RoundWinnersRequest>(
                payloadJson,
                new JsonSerializerOptions(JsonSerializerDefaults.Web));
            Assert.NotNull(payload);
            Assert.True(Guid.TryParse(payload.EventId, out _));
            Assert.Equal("champion", payload.Tier);
            Assert.Single(payload.Winners);
        }

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fixture.MatchResults.RecordMatchResultAsync(new RecordMatchResultRequestPayload(
                created.TournamentId,
                finalMatch.Id,
                Player1Points: 0,
                Player2Points: 3,
                Player2ThreePointFinishes: 1)));

        Assert.Contains("round winner rewards have already been queued", exception.Message);
    }

    [Fact]
    public async Task QueueSnapshot_ReplacesOlderPendingMatchupSnapshot()
    {
        await using var fixture = await RestTournamentFixture.CreateAsync();
        var created = await fixture.Lifecycle.CreateTournamentFromRestAsync(new CreateTournamentRequest(
            "matchup-snapshot-test",
            "Matchup Snapshot Test",
            [
                new TournamentEntrant("BladeFan", "twitch", "Wizard Rod 5-70 Ball"),
                new TournamentEntrant("SpinMaster", "youtube", "Dran Sword 3-60 F")
            ]));
        var snapshot = await fixture.Query.GetTournamentAsync(created.TournamentId);
        Assert.NotNull(snapshot);

        await fixture.Outbox.QueueSnapshotAsync(snapshot);
        await fixture.Outbox.QueueSnapshotAsync(snapshot with { Matches = Array.Empty<TournamentMatch>() });

        var pending = await fixture.Outbox.GetPendingAsync(100);
        var matchupNotification = Assert.Single(pending.Where(item => item.EndpointPath == TournamentRestOutboxService.MatchupsPath));
        var payload = JsonSerializer.Deserialize<TournamentMatchupsRequest>(
            matchupNotification.PayloadJson,
            new JsonSerializerOptions(JsonSerializerDefaults.Web));

        Assert.NotNull(payload);
        Assert.Equal(created.TournamentId.ToString(), payload.TournamentId);
        Assert.Empty(payload.Matchups);
    }

    [Theory]
    [InlineData(16, 1, "top16")]
    [InlineData(16, 2, "top8")]
    [InlineData(16, 3, "top4")]
    [InlineData(16, 4, "champion")]
    [InlineData(8, 1, "top8")]
    [InlineData(8, 2, "top4")]
    [InlineData(8, 3, "champion")]
    [InlineData(4, 1, "top4")]
    [InlineData(4, 2, "champion")]
    public void ResolveRewardTier_ReturnsTheTierForTheCompletedCutRound(
        int topCutSize,
        int roundNumber,
        string expectedTier)
    {
        Assert.Equal(expectedTier, TournamentRestOutboxService.ResolveRewardTier(topCutSize, roundNumber));
    }

    [Fact]
    public void SharedRestContracts_SerializeWithStableCamelCaseJsonNames()
    {
        var request = new CreateTournamentRequest(
            "external-1",
            "Stream Cup",
            [new TournamentEntrant("BladeFan", "twitch", "Wizard Rod 5-70 Ball", "Wizard Rod")]);

        var json = JsonSerializer.Serialize(request, new JsonSerializerOptions(JsonSerializerDefaults.Web));

        Assert.Contains("\"externalTournamentId\":\"external-1\"", json);
        Assert.Contains("\"players\":[", json);
        Assert.Contains("\"username\":\"BladeFan\"", json);
        Assert.Contains("\"platform\":\"twitch\"", json);
        Assert.Contains("\"combo\":\"Wizard Rod 5-70 Ball\"", json);
        Assert.Contains("\"displayName\":\"Wizard Rod\"", json);
    }

    [Fact]
    public async Task DatabaseInitializer_MigratesExistingSchemaForPlayerAndMatchFieldsAndRestIntegration()
    {
        var directory = Path.Combine(Path.GetTempPath(), "beyblade-rest-migration-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var databasePath = Path.Combine(directory, "legacy.db");
            var connectionString = new SqliteConnectionStringBuilder { DataSource = databasePath }.ToString();
            await using (var connection = new SqliteConnection(connectionString))
            {
                await connection.OpenAsync();
                await using var command = new SqliteCommand(
                    """
                    CREATE TABLE tournaments (
                        id INTEGER PRIMARY KEY AUTOINCREMENT,
                        name TEXT NOT NULL,
                        status TEXT NOT NULL DEFAULT 'Swiss',
                        swiss_rounds_total INTEGER NOT NULL DEFAULT 4,
                        current_round INTEGER NOT NULL DEFAULT 1,
                        top_cut_size INTEGER NOT NULL DEFAULT 8,
                        include_third_place_match INTEGER NOT NULL DEFAULT 0,
                        created_at TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP,
                        completed_at TEXT NULL
                    );
                    INSERT INTO tournaments(name) VALUES ('Existing Tournament');

                    -- Simulate the player and match tables from before contact information
                    -- and per-match Beyblade combos were added.
                    CREATE TABLE players (
                        id INTEGER PRIMARY KEY AUTOINCREMENT,
                        username TEXT NOT NULL UNIQUE,
                        display_name TEXT NOT NULL,
                        created_at TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP
                    );
                    CREATE TABLE matches (
                        id INTEGER PRIMARY KEY AUTOINCREMENT,
                        tournament_id INTEGER NOT NULL,
                        round_number INTEGER NOT NULL DEFAULT 1,
                        bracket_slot INTEGER NOT NULL DEFAULT 1,
                        player1_entry_id INTEGER NOT NULL,
                        player2_entry_id INTEGER NULL
                    );

                    -- Simulate the table shape created by the previous app version.
                    CREATE TABLE tournament_rest_entrants (
                        tournament_entry_id INTEGER PRIMARY KEY,
                        external_username TEXT NOT NULL,
                        platform TEXT NOT NULL,
                        combo TEXT NULL
                    );
                    """,
                    connection);
                await command.ExecuteNonQueryAsync();
            }

            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:TournamentDb"] = connectionString
                })
                .Build();
            using var loggerFactory = LoggerFactory.Create(_ => { });
            var initializer = new DatabaseInitializer(configuration, loggerFactory.CreateLogger<DatabaseInitializer>());
            await initializer.InitializeAsync();

            await using var verifyConnection = new SqliteConnection(connectionString);
            await verifyConnection.OpenAsync();
            var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            await using (var info = new SqliteCommand("PRAGMA table_info(tournaments);", verifyConnection))
            await using (var reader = await info.ExecuteReaderAsync())
            {
                while (await reader.ReadAsync()) columns.Add(reader.GetString(reader.GetOrdinal("name")));
            }

            Assert.Contains("should_post_rest_updates", columns);
            Assert.Contains("external_tournament_id", columns);

            var playerColumns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            await using (var playerInfo = new SqliteCommand("PRAGMA table_info(players);", verifyConnection))
            await using (var playerReader = await playerInfo.ExecuteReaderAsync())
            {
                while (await playerReader.ReadAsync())
                    playerColumns.Add(playerReader.GetString(playerReader.GetOrdinal("name")));
            }
            Assert.Contains("contact_info", playerColumns);

            var matchColumns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            await using (var matchInfo = new SqliteCommand("PRAGMA table_info(matches);", verifyConnection))
            await using (var matchReader = await matchInfo.ExecuteReaderAsync())
            {
                while (await matchReader.ReadAsync())
                    matchColumns.Add(matchReader.GetString(matchReader.GetOrdinal("name")));
            }
            Assert.Contains("player1_beyblades", matchColumns);
            Assert.Contains("player2_beyblades", matchColumns);
            Assert.Contains("player1_played_by", matchColumns);
            Assert.Contains("player2_played_by", matchColumns);

            var entrantColumns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            await using (var entrantInfo = new SqliteCommand("PRAGMA table_info(tournament_rest_entrants);", verifyConnection))
            await using (var entrantReader = await entrantInfo.ExecuteReaderAsync())
            {
                while (await entrantReader.ReadAsync())
                    entrantColumns.Add(entrantReader.GetString(entrantReader.GetOrdinal("name")));
            }
            Assert.Contains("combo", entrantColumns);
            Assert.Contains("display_name", entrantColumns);

            Assert.Equal("Existing Tournament", await new SqliteCommand(
                "SELECT name FROM tournaments WHERE id = 1;", verifyConnection).ExecuteScalarAsync());

            foreach (var table in new[] { "tournament_rest_entrants", "rest_notification_outbox" })
            {
                await using var tableCheck = new SqliteCommand(
                    "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name=@name;", verifyConnection);
                tableCheck.Parameters.AddWithValue("@name", table);
                Assert.Equal(1L, Convert.ToInt64(await tableCheck.ExecuteScalarAsync()));
            }
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    private sealed class RestTournamentFixture : IAsyncDisposable
    {
        private readonly string _directory;
        private readonly ILoggerFactory _loggerFactory;

        public TournamentDbAccess Db { get; }
        public TournamentLifecycleService Lifecycle { get; }
        public TournamentQueryService Query { get; }
        public MatchResultService MatchResults { get; }
        public TournamentRestOutboxService Outbox { get; }

        private RestTournamentFixture(
            string directory,
            ILoggerFactory loggerFactory,
            TournamentDbAccess db,
            TournamentLifecycleService lifecycle,
            TournamentQueryService query,
            MatchResultService matchResults,
            TournamentRestOutboxService outbox)
        {
            _directory = directory;
            _loggerFactory = loggerFactory;
            Db = db;
            Lifecycle = lifecycle;
            Query = query;
            MatchResults = matchResults;
            Outbox = outbox;
        }

        public static async Task<RestTournamentFixture> CreateAsync()
        {
            var directory = Path.Combine(Path.GetTempPath(), "beyblade-rest-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            var connectionString = new SqliteConnectionStringBuilder
            {
                DataSource = Path.Combine(directory, "tournament.db")
            }.ToString();
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:TournamentDb"] = connectionString
                })
                .Build();
            var loggerFactory = LoggerFactory.Create(_ => { });
            var db = new TournamentDbAccess(configuration);
            var initializer = new DatabaseInitializer(configuration, loggerFactory.CreateLogger<DatabaseInitializer>());
            await initializer.InitializeAsync();

            var swiss = new SwissPairingEngine();
            var bracket = new SingleEliminationBracketEngine();
            var query = new TournamentQueryService(db);
            var progression = new RoundProgressionService(
                db,
                query,
                new TournamentProgression(swiss, bracket),
                loggerFactory.CreateLogger<RoundProgressionService>());
            var lifecycle = new TournamentLifecycleService(
                db,
                loggerFactory.CreateLogger<TournamentLifecycleService>(),
                new TournamentFormatPlanner(),
                swiss,
                bracket);
            var matchResults = new MatchResultService(
                db,
                query,
                progression,
                loggerFactory.CreateLogger<MatchResultService>());
            var outbox = new TournamentRestOutboxService(
                configuration,
                loggerFactory.CreateLogger<TournamentRestOutboxService>());

            return new RestTournamentFixture(directory, loggerFactory, db, lifecycle, query, matchResults, outbox);
        }

        public ValueTask DisposeAsync()
        {
            _loggerFactory.Dispose();
            if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
            return ValueTask.CompletedTask;
        }
    }
}
