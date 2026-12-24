using BeybladeTournamentServer.Data;
using BeybladeTournamentServer.Services;
using BeybladeTournamentServer.SocketMessage;
using BeybladeTournamentServer.TournamentLogic;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Xunit;

namespace BeybladeTournamentServer.Tests;

/// <summary>
/// Exercises the real SQLite transaction path used when a match result is first recorded
/// and later corrected. These tests intentionally cover persistence and statistics together;
/// progression rules are covered without a database by TournamentProgressionTests.
/// </summary>
public sealed class MatchResultServiceIntegrationTests
{
  [Fact]
  public async Task CorrectingCompletedMatch_ReversesPreviousResultAndAppliesReplacement()
  {
    await using var fixture = await TournamentFixture.CreateAsync();
    var match = await fixture.GetOpeningMatchAsync();

    await fixture.MatchResults.RecordMatchResultAsync(new RecordMatchResultRequestPayload(
        fixture.TournamentId,
        match.MatchId,
        Player1Points: 3,
        Player2Points: 2,
        Player1ThreePointFinishes: 1,
        Player2TwoPointFinishes: 1));

    await fixture.MatchResults.RecordMatchResultAsync(new RecordMatchResultRequestPayload(
        fixture.TournamentId,
        match.MatchId,
        Player1Points: 1,
        Player2Points: 3,
        Player1OnePointFinishes: 1,
        Player2ThreePointFinishes: 1));

    var player1 = await fixture.GetEntryStatsAsync(match.Player1EntryId);
    var player2 = await fixture.GetEntryStatsAsync(match.Player2EntryId);
    var player1Lifetime = await fixture.GetLifetimeStatsAsync(match.Player1Id);
    var player2Lifetime = await fixture.GetLifetimeStatsAsync(match.Player2Id);
    var player1LostFinishes = await fixture.GetLifetimeLostFinishesAsync(match.Player1Id);
    var player2LostFinishes = await fixture.GetLifetimeLostFinishesAsync(match.Player2Id);

    Assert.Equal((0, 1, 1, 3, 0, 0, 1), player1);
    Assert.Equal((1, 0, 3, 1, 1, 0, 0), player2);
    Assert.Equal((0, 1, 1, 3, 0, 0, 1), player1Lifetime);
    Assert.Equal((1, 0, 3, 1, 1, 0, 0), player2Lifetime);
    Assert.Equal((1, 0, 0), player1LostFinishes);
    Assert.Equal((0, 0, 1), player2LostFinishes);

    var persisted = await fixture.GetMatchResultAsync(match.MatchId);
    Assert.Equal((1, 3, 0, 0, 1, 1, 0), persisted);
  }


  [Fact]
  public async Task CorrectingFinalKnockoutMatch_UpdatesEliminationForBothPlayers()
  {
    await using var fixture = await TournamentFixture.CreateAsync(playerCount: 2, swissRounds: 1, topCutSize: 2);
    var swissMatch = (await fixture.GetMatchesAsync(MatchStageValues.Swiss, roundNumber: 1)).Single();
    await fixture.MatchResults.RecordMatchResultAsync(new RecordMatchResultRequestPayload(
        fixture.TournamentId, swissMatch.MatchId, Player1Points: 3, Player2Points: 1,
        Player1ThreePointFinishes: 1, Player2OnePointFinishes: 1));

    var final = (await fixture.GetMatchesAsync(MatchStageValues.TopCut, roundNumber: 1)).Single();
    await fixture.MatchResults.RecordMatchResultAsync(new RecordMatchResultRequestPayload(
        fixture.TournamentId, final.MatchId, Player1Points: 3, Player2Points: 2,
        Player1ThreePointFinishes: 1, Player2TwoPointFinishes: 1));

    Assert.True(await fixture.IsEntryEliminatedAsync(final.Player2EntryId));
    Assert.False(await fixture.IsEntryEliminatedAsync(final.Player1EntryId));

    await fixture.MatchResults.RecordMatchResultAsync(new RecordMatchResultRequestPayload(
        fixture.TournamentId, final.MatchId, Player1Points: 2, Player2Points: 3,
        Player1TwoPointFinishes: 1, Player2ThreePointFinishes: 1));

    Assert.True(await fixture.IsEntryEliminatedAsync(final.Player1EntryId));
    Assert.False(await fixture.IsEntryEliminatedAsync(final.Player2EntryId));
  }

  [Fact]
  public async Task CorrectingKnockoutWinner_AfterNextRoundPlayed_IsRejectedWithoutChanges()
  {
    await using var fixture = await TournamentFixture.CreateAsync(playerCount: 4, swissRounds: 1, topCutSize: 4);
    var swissMatches = await fixture.GetMatchesAsync(MatchStageValues.Swiss, roundNumber: 1);
    Assert.Equal(2, swissMatches.Count);

    foreach (var match in swissMatches)
    {
      await fixture.MatchResults.RecordMatchResultAsync(new RecordMatchResultRequestPayload(
          fixture.TournamentId, match.MatchId, Player1Points: 3, Player2Points: 1,
          Player1ThreePointFinishes: 1, Player2OnePointFinishes: 1));
    }

    var semifinals = await fixture.GetMatchesAsync(MatchStageValues.TopCut, roundNumber: 1);
    Assert.Equal(2, semifinals.Count);
    foreach (var match in semifinals)
    {
      await fixture.MatchResults.RecordMatchResultAsync(new RecordMatchResultRequestPayload(
          fixture.TournamentId, match.MatchId, Player1Points: 3, Player2Points: 2,
          Player1ThreePointFinishes: 1, Player2TwoPointFinishes: 1));
    }

    var final = Assert.Single(await fixture.GetMatchesAsync(MatchStageValues.TopCut, roundNumber: 2));
    await fixture.MatchResults.RecordMatchResultAsync(new RecordMatchResultRequestPayload(
        fixture.TournamentId, final.MatchId, Player1Points: 3, Player2Points: 0));

    var target = semifinals[0];
    var resultBefore = await fixture.GetMatchResultAsync(target.MatchId);
    var player1StatsBefore = await fixture.GetEntryStatsAsync(target.Player1EntryId);
    var player2StatsBefore = await fixture.GetEntryStatsAsync(target.Player2EntryId);

    var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
        fixture.MatchResults.RecordMatchResultAsync(new RecordMatchResultRequestPayload(
            fixture.TournamentId, target.MatchId, Player1Points: 1, Player2Points: 3,
            Player1OnePointFinishes: 1, Player2ThreePointFinishes: 1)));

    Assert.Contains("later round has already been played", exception.Message);
    Assert.Equal(resultBefore, await fixture.GetMatchResultAsync(target.MatchId));
    Assert.Equal(player1StatsBefore, await fixture.GetEntryStatsAsync(target.Player1EntryId));
    Assert.Equal(player2StatsBefore, await fixture.GetEntryStatsAsync(target.Player2EntryId));
  }

  [Fact]
  public async Task CorrectingKnockoutWinner_BeforeNextRoundPlayed_RebuildsNextRound()
  {
    await using var fixture = await TournamentFixture.CreateAsync(playerCount: 4, swissRounds: 0, topCutSize: 4);
    var semifinals = await fixture.GetMatchesAsync(MatchStageValues.TopCut, roundNumber: 1);
    foreach (var match in semifinals)
    {
      await fixture.MatchResults.RecordMatchResultAsync(new RecordMatchResultRequestPayload(
          fixture.TournamentId, match.MatchId, Player1Points: 3, Player2Points: 2));
    }

    await fixture.MatchResults.RecordMatchResultAsync(new RecordMatchResultRequestPayload(
        fixture.TournamentId, semifinals[0].MatchId, Player1Points: 1, Player2Points: 3));

    var final = Assert.Single(await fixture.GetMatchesAsync(MatchStageValues.TopCut, roundNumber: 2));
    Assert.Equal(semifinals[0].Player2EntryId, final.Player1EntryId);
    Assert.True(await fixture.IsEntryEliminatedAsync(semifinals[0].Player1EntryId));
    Assert.False(await fixture.IsEntryEliminatedAsync(semifinals[0].Player2EntryId));
    Assert.Equal((0, 1, 1, 3, 0, 0, 0), await fixture.GetEntryStatsAsync(semifinals[0].Player1EntryId));
  }

  [Fact]
  public async Task UpdatingMatchBeyblades_PersistsSeparateCombosForEachParticipant()
  {
    await using var fixture = await TournamentFixture.CreateAsync();
    var match = await fixture.GetOpeningMatchAsync();

    var player1Combo = "Wizard Rod 1-60 Hexa\nDran Sword 1-80 Rush";
    var player2Combo = "Bullet Griffin Free Ball";

    var afterPlayer1 = await fixture.MatchBeyblades.UpdateAsync(new UpdateMatchBeybladesRequestPayload(
        fixture.TournamentId,
        match.MatchId,
        match.Player1EntryId,
        player1Combo));

    var afterPlayer2 = await fixture.MatchBeyblades.UpdateAsync(new UpdateMatchBeybladesRequestPayload(
        fixture.TournamentId,
        match.MatchId,
        match.Player2EntryId,
        player2Combo));

    var savedMatch = afterPlayer2.Matches.Single(item => item.Id == match.MatchId);
    Assert.Equal(player1Combo, savedMatch.Player1Beyblades);
    Assert.Equal(player2Combo, savedMatch.Player2Beyblades);

    var reloaded = await fixture.Query.GetTournamentAsync(fixture.TournamentId);
    var reloadedMatch = Assert.Single(reloaded!.Matches.Where(item => item.Id == match.MatchId));
    Assert.Equal(player1Combo, reloadedMatch.Player1Beyblades);
    Assert.Equal(player2Combo, reloadedMatch.Player2Beyblades);

    await Assert.ThrowsAsync<ArgumentException>(() => fixture.MatchBeyblades.UpdateAsync(
        new UpdateMatchBeybladesRequestPayload(
            fixture.TournamentId,
            match.MatchId,
            long.MaxValue,
            "Not a participant")));
  }

  [Fact]
  public async Task QueryService_ReturnsNextMatchAndPagedPastTournamentResults()
  {
    await using var fixture = await TournamentFixture.CreateAsync();

    var next = await fixture.Query.GetNextMatchAsync(fixture.TournamentId);
    Assert.Equal(NextMatchStatusValues.MatchAvailable, next.Status);
    Assert.NotNull(next.NextMatch);
    Assert.Equal(fixture.TournamentId, next.NextMatch.TournamentId);

    await using (var connection = await fixture.OpenConnectionAsync())
    {
      await using var command = new SqliteCommand(
          "UPDATE tournaments SET status = @status, completed_at = CURRENT_TIMESTAMP WHERE id = @id;", connection);
      command.Parameters.AddWithValue("@status", TournamentStatusValues.Completed);
      command.Parameters.AddWithValue("@id", fixture.TournamentId);
      await command.ExecuteNonQueryAsync();
    }

    await using (var connection = await fixture.OpenConnectionAsync())
    {
      await using var command = new SqliteCommand(
          "UPDATE matches SET is_completed = 1 WHERE tournament_id = @id;", connection);
      command.Parameters.AddWithValue("@id", fixture.TournamentId);
      await command.ExecuteNonQueryAsync();
    }

    var past = await fixture.Query.GetPastTournamentsAsync(new GetPastTournamentsRequestPayload(Limit: 1, Offset: 0));
    Assert.Equal(1, past.TotalCount);
    Assert.Single(past.Tournaments);
    Assert.Equal(fixture.TournamentId, past.Tournaments[0].Id);
    Assert.Equal(1, past.Limit);
    Assert.Equal(0, past.Offset);

    var completedNext = await fixture.Query.GetNextMatchAsync(fixture.TournamentId);
    Assert.Equal(NextMatchStatusValues.TournamentCompleted, completedNext.Status);
    Assert.Null(completedNext.NextMatch);
  }

  [Fact]
  public async Task InvalidTiedResult_DoesNotChangePersistedMatchOrStatistics()
  {
    await using var fixture = await TournamentFixture.CreateAsync();
    var match = await fixture.GetOpeningMatchAsync();

    await fixture.MatchResults.RecordMatchResultAsync(new RecordMatchResultRequestPayload(
        fixture.TournamentId,
        match.MatchId,
        Player1Points: 3,
        Player2Points: 2,
        Player1ThreePointFinishes: 1,
        Player2TwoPointFinishes: 1));

    var before = await fixture.GetMatchResultAsync(match.MatchId);
    var statsBefore = await fixture.GetEntryStatsAsync(match.Player1EntryId);

    await Assert.ThrowsAsync<ArgumentException>(() =>
        fixture.MatchResults.RecordMatchResultAsync(new RecordMatchResultRequestPayload(
            fixture.TournamentId,
            match.MatchId,
            Player1Points: 2,
            Player2Points: 2)));

    Assert.Equal(before, await fixture.GetMatchResultAsync(match.MatchId));
    Assert.Equal(statsBefore, await fixture.GetEntryStatsAsync(match.Player1EntryId));
  }

  [Fact]
  public async Task Statistics_AreRebuiltFromMatches_WhateverTheStoredTotalsSaid()
  {
    await using var fixture = await TournamentFixture.CreateAsync();
    var match = await fixture.GetOpeningMatchAsync();
    await fixture.ExecuteAsync(
        "UPDATE tournament_entries SET wins = 9, points_given = 99; UPDATE player_lifetime_stats SET losses = 9;");

    await fixture.MatchResults.RecordMatchResultAsync(new RecordMatchResultRequestPayload(
        fixture.TournamentId, match.MatchId, Player1Points: 3, Player2Points: 0, Player1ThreePointFinishes: 1));

    Assert.Equal((1, 0, 3, 0, 1, 0, 0), await fixture.GetEntryStatsAsync(match.Player1EntryId));
    Assert.Equal((0, 1, 0, 3, 0, 0, 0), await fixture.GetEntryStatsAsync(match.Player2EntryId));
    Assert.Equal((1, 0, 3, 0, 1, 0, 0), await fixture.GetLifetimeStatsAsync(match.Player1Id));
    Assert.Equal((0, 1, 0, 3, 0, 0, 0), await fixture.GetLifetimeStatsAsync(match.Player2Id));
  }

  [Fact]
  public async Task SwappingAPlayer_KeepsFinishedMatchesOnTheRecordOfWhoeverPlayedThem()
  {
    await using var fixture = await TournamentFixture.CreateAsync();
    var match = await fixture.GetOpeningMatchAsync();
    await fixture.MatchResults.RecordMatchResultAsync(new RecordMatchResultRequestPayload(
        fixture.TournamentId, match.MatchId, Player1Points: 3, Player2Points: 1));

    var snapshot = await fixture.Edits.SwapPlayerAsync(new SwapTournamentPlayerRequestPayload(
        fixture.TournamentId, match.Player1EntryId, "substitute", "Substitute"));
    var substituteId = snapshot.Players.Single(player => player.EntryId == match.Player1EntryId).PlayerId;

    // Correcting the old match changes the original player's career, not the substitute's.
    await fixture.MatchResults.RecordMatchResultAsync(new RecordMatchResultRequestPayload(
        fixture.TournamentId, match.MatchId, Player1Points: 1, Player2Points: 4));
    Assert.Equal((0, 1, 1, 4, 0, 0, 0), await fixture.GetLifetimeStatsAsync(match.Player1Id));
    Assert.Equal((0, 0, 0, 0, 0, 0, 0), await fixture.GetLifetimeStatsAsync(substituteId));

    // The substitute's own match counts for them, and the roster slot carries both results.
    var next = Assert.Single(await fixture.GetMatchesAsync("Swiss", 2));
    var slotIsPlayer1 = next.Player1EntryId == match.Player1EntryId;
    await fixture.MatchResults.RecordMatchResultAsync(new RecordMatchResultRequestPayload(
        fixture.TournamentId, next.MatchId, Player1Points: slotIsPlayer1 ? 5 : 0, Player2Points: slotIsPlayer1 ? 0 : 5));
    Assert.Equal((0, 1, 1, 4, 0, 0, 0), await fixture.GetLifetimeStatsAsync(match.Player1Id));
    Assert.Equal((1, 0, 5, 0, 0, 0, 0), await fixture.GetLifetimeStatsAsync(substituteId));
    Assert.Equal((1, 1, 6, 4, 0, 0, 0), await fixture.GetEntryStatsAsync(match.Player1EntryId));
  }

  [Fact]
  public async Task CorrectingOnlyAnEarlierScore_DoesNotReviveAPlayerWhoLostLater()
  {
    await using var fixture = await TournamentFixture.CreateAsync(playerCount: 8, swissRounds: 0, topCutSize: 8);
    var quarterfinals = await fixture.GetMatchesAsync("TopCut", 1);
    foreach (var match in quarterfinals) await RecordAsync(match, 4, 1);
    var semifinal = (await fixture.GetMatchesAsync("TopCut", 2))[0];
    await RecordAsync(semifinal, 0, 4);
    Assert.True(await fixture.IsEntryEliminatedAsync(semifinal.Player1EntryId));

    // Same winner, corrected score, in the quarterfinal that player won earlier.
    await RecordAsync(quarterfinals.Single(match => match.Player1EntryId == semifinal.Player1EntryId), 5, 2);

    Assert.True(await fixture.IsEntryEliminatedAsync(semifinal.Player1EntryId));
    Assert.False(await fixture.IsEntryEliminatedAsync(semifinal.Player2EntryId));

    Task RecordAsync(OpeningMatch match, int player1Points, int player2Points) =>
        fixture.MatchResults.RecordMatchResultAsync(new RecordMatchResultRequestPayload(
            fixture.TournamentId, match.MatchId, player1Points, player2Points));
  }

  private sealed class TournamentFixture : IAsyncDisposable
  {
    private readonly string _directory;
    private readonly TournamentDbAccess _db;
    private readonly ILoggerFactory _loggerFactory;

    public long TournamentId { get; }
    public MatchResultService MatchResults { get; }
    public MatchBeybladesService MatchBeyblades { get; }
    public TournamentQueryService Query { get; }
    public TournamentEditService Edits { get; }

    private TournamentFixture(
        string directory,
        TournamentDbAccess db,
        ILoggerFactory loggerFactory,
        long tournamentId,
        MatchResultService matchResults,
        MatchBeybladesService matchBeyblades,
        TournamentQueryService query,
        TournamentEditService edits)
    {
      _directory = directory;
      _db = db;
      _loggerFactory = loggerFactory;
      TournamentId = tournamentId;
      MatchResults = matchResults;
      MatchBeyblades = matchBeyblades;
      Query = query;
      Edits = edits;
    }

    public static async Task<TournamentFixture> CreateAsync(
        int playerCount = 2,
        int swissRounds = 2,
        int topCutSize = 2)
    {
      var directory = Path.Combine(Path.GetTempPath(), "beyblade-tests-" + Guid.NewGuid().ToString("N"));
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
      var players = Enumerable.Range(1, playerCount)
          .Select(index => new TournamentSetupPlayer($"player_{index}", $"Player {index}"))
          .ToArray();
      var created = await lifecycle.CreateTournamentAsync(new StartTournamentRequestPayload(
          Name: "Integration Test",
          SwissRoundsTotal: swissRounds,
          TopCutSize: topCutSize,
          Players: players));
      var matchResults = new MatchResultService(
          db,
          query,
          progression,
          loggerFactory.CreateLogger<MatchResultService>());
      var matchBeyblades = new MatchBeybladesService(db, query);

      return new TournamentFixture(
          directory, db, loggerFactory, created.TournamentId, matchResults, matchBeyblades, query,
          new TournamentEditService(db, query, progression, loggerFactory.CreateLogger<TournamentEditService>()));
    }

    public Task<SqliteConnection> OpenConnectionAsync() => _db.OpenConnectionAsync();

    public async Task ExecuteAsync(string sql)
    {
      await using var connection = await _db.OpenConnectionAsync();
      await using var command = new SqliteCommand(sql, connection);
      await command.ExecuteNonQueryAsync();
    }

    public async Task<List<OpeningMatch>> GetMatchesAsync(string stage, int roundNumber)
    {
      var matches = new List<OpeningMatch>();
      await using var connection = await _db.OpenConnectionAsync();
      await using var command = new SqliteCommand(
          """
          SELECT m.id, m.player1_entry_id, m.player2_entry_id, p1.player_id, p2.player_id
          FROM matches m
          JOIN tournament_entries p1 ON p1.id = m.player1_entry_id
          JOIN tournament_entries p2 ON p2.id = m.player2_entry_id
          WHERE m.tournament_id = @tournamentId
            AND m.stage = @stage
            AND m.round_number = @roundNumber
          ORDER BY m.bracket_slot;
          """, connection);
      command.Parameters.AddWithValue("@tournamentId", TournamentId);
      command.Parameters.AddWithValue("@stage", stage);
      command.Parameters.AddWithValue("@roundNumber", roundNumber);
      await using var reader = await command.ExecuteReaderAsync();
      while (await reader.ReadAsync())
      {
        matches.Add(new OpeningMatch(
            reader.GetInt64(0), reader.GetInt64(1), reader.GetInt64(2),
            reader.GetInt64(3), reader.GetInt64(4)));
      }

      return matches;
    }

    public async Task<bool> IsEntryEliminatedAsync(long entryId)
    {
      await using var connection = await _db.OpenConnectionAsync();
      await using var command = new SqliteCommand(
          "SELECT is_eliminated FROM tournament_entries WHERE id = @id;", connection);
      command.Parameters.AddWithValue("@id", entryId);
      return Convert.ToInt32(await command.ExecuteScalarAsync()) != 0;
    }

    public async Task<OpeningMatch> GetOpeningMatchAsync()
    {
      await using var connection = await _db.OpenConnectionAsync();
      await using var command = new SqliteCommand(
          """
          SELECT m.id, m.player1_entry_id, m.player2_entry_id, p1.player_id, p2.player_id
          FROM matches m
          JOIN tournament_entries p1 ON p1.id = m.player1_entry_id
          JOIN tournament_entries p2 ON p2.id = m.player2_entry_id
          WHERE m.tournament_id = @tournamentId AND m.stage = 'Swiss' AND m.round_number = 1
          LIMIT 1;
          """, connection);
      command.Parameters.AddWithValue("@tournamentId", TournamentId);
      await using var reader = await command.ExecuteReaderAsync();
      Assert.True(await reader.ReadAsync());
      return new OpeningMatch(
          reader.GetInt64(0), reader.GetInt64(1), reader.GetInt64(2),
          reader.GetInt64(3), reader.GetInt64(4));
    }

    public Task<(int Wins, int Losses, int PointsGiven, int PointsReceived, int Three, int Two, int One)> GetEntryStatsAsync(long entryId) =>
        ReadStatsAsync("""
            SELECT wins, losses, points_given, points_received,
                   three_point_finishes, two_point_finishes, one_point_finishes
            FROM tournament_entries WHERE id = @id;
            """, entryId);

    public Task<(int Wins, int Losses, int PointsGiven, int PointsReceived, int Three, int Two, int One)> GetLifetimeStatsAsync(long playerId) =>
        ReadStatsAsync("""
            SELECT wins, losses, points_given, points_received,
                   three_point_finishes, two_point_finishes, one_point_finishes
            FROM player_lifetime_stats WHERE player_id = @id;
            """, playerId);

    public async Task<(int Three, int Two, int One)> GetLifetimeLostFinishesAsync(long playerId)
    {
      await using var connection = await _db.OpenConnectionAsync();
      await using var command = new SqliteCommand(
          "SELECT three_point_lost, two_point_lost, one_point_lost FROM player_lifetime_stats WHERE player_id = @id;",
          connection);
      command.Parameters.AddWithValue("@id", playerId);
      await using var reader = await command.ExecuteReaderAsync();
      Assert.True(await reader.ReadAsync());
      return (reader.GetInt32(0), reader.GetInt32(1), reader.GetInt32(2));
    }

    private async Task<(int, int, int, int, int, int, int)> ReadStatsAsync(string sql, long id)
    {
      await using var connection = await _db.OpenConnectionAsync();
      await using var command = new SqliteCommand(sql, connection);
      command.Parameters.AddWithValue("@id", id);
      await using var reader = await command.ExecuteReaderAsync();
      Assert.True(await reader.ReadAsync());
      return (reader.GetInt32(0), reader.GetInt32(1), reader.GetInt32(2), reader.GetInt32(3),
          reader.GetInt32(4), reader.GetInt32(5), reader.GetInt32(6));
    }

    public async Task<(int P1, int P2, int P1Three, int P1Two, int P1One, int P2Three, int P2Two)> GetMatchResultAsync(long matchId)
    {
      await using var connection = await _db.OpenConnectionAsync();
      await using var command = new SqliteCommand(
          """
          SELECT player1_points, player2_points,
                 player1_three_point_finishes, player1_two_point_finishes, player1_one_point_finishes,
                 player2_three_point_finishes, player2_two_point_finishes
          FROM matches WHERE id = @id;
          """, connection);
      command.Parameters.AddWithValue("@id", matchId);
      await using var reader = await command.ExecuteReaderAsync();
      Assert.True(await reader.ReadAsync());
      return (reader.GetInt32(0), reader.GetInt32(1), reader.GetInt32(2), reader.GetInt32(3),
          reader.GetInt32(4), reader.GetInt32(5), reader.GetInt32(6));
    }

    public ValueTask DisposeAsync()
    {
      _loggerFactory.Dispose();
      if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
      return ValueTask.CompletedTask;
    }
  }

  private sealed record OpeningMatch(long MatchId, long Player1EntryId, long Player2EntryId, long Player1Id, long Player2Id);
}
