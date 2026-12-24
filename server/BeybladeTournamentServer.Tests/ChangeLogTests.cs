using System.Text.Json;
using BeybladeTournamentServer.SocketMessage;
using Xunit;

namespace BeybladeTournamentServer.Tests;

public sealed class ChangeLogTests
{
    [Theory]
    [InlineData(4, 2, 2, false)]
    [InlineData(5, 2, 4, true)]
    [InlineData(12, 3, 8, true)]
    [InlineData(6, 0, 6, true)]
    [InlineData(3, 1, 0, false)]
    public async Task UndoingEveryResult_WalksBackThroughExactlyTheSameStates(
        int players, int swissRounds, int topCut, bool thirdPlace)
    {
        await using var harness = await EventHarness.StartAsync();
        var client = await harness.ConnectOperatorAsync();
        var state = await client.StartAsync(players, swissRounds, topCut, thirdPlace, stadiums: 2);
        var history = new Stack<string>();
        var number = 0;
        while (state.Matches.FirstOrDefault(match => !match.IsCompleted) is { } open)
        {
            history.Push(await DescribeAsync(harness, state));
            state = ++number % 3 == 0
                ? await client.ScoreAsync(state, open, 2, 4)
                : await client.ScoreAsync(state, open, 4, number % 3);
        }

        Assert.Equal(TournamentStatusValues.Completed, state.Tournament.Status);
        while (history.TryPop(out var expected))
        {
            state = await client.UndoNewestAsync(state.Tournament.Id);
            Assert.Equal(expected, await DescribeAsync(harness, state));
        }

        // The start itself cannot be undone, and the event can be played again from here.
        Assert.DoesNotContain(await client.ChangesAsync(state.Tournament.Id), change => change.CanUndo);
        Assert.Equal(TournamentStatusValues.Completed, (await client.PlayAsync(state)).Tournament.Status);
    }

    [Fact]
    public async Task Undo_TakesBackDropsSwapsSettingsAndCombos()
    {
        await using var harness = await EventHarness.StartAsync();
        var client = await harness.ConnectOperatorAsync(name: "Kai");
        var state = await client.StartAsync(players: 5);
        var id = state.Tournament.Id;
        state = await client.ScoreAsync(state, state.Matches.First(match => !match.IsCompleted), 4, 0);
        var untouched = await DescribeAsync(harness, state);
        var entryId = state.Standings.First(standing => standing.Wins == 0 && standing.Byes == 0).Player.EntryId;
        var match = state.Matches.First(item => !item.IsCompleted);

        (string Type, object Payload, string Description)[] changes =
        [
            (SocketMessageTypes.DropTournamentPlayer, new { tournamentId = id, entryId }, "Dropped "),
            (SocketMessageTypes.SwapTournamentPlayer,
                new { tournamentId = id, entryId, username = "new", displayName = "Newcomer" }, "for Newcomer"),
            (SocketMessageTypes.UpdateTournament,
                new { tournamentId = id, name = "Cup", swissRoundsTotal = 3, topCutSize = 4, includeThirdPlaceMatch = true, stadiumCount = 2 },
                "Swiss rounds from 2 to 3"),
            (SocketMessageTypes.UpdateMatchBeyblades,
                new { tournamentId = id, matchId = match.Id, entryId = match.Player1.EntryId, beyblades = "Dran Sword 3-60F" },
                $"Beyblades of {match.Player1.DisplayName} (Swiss round 1)")
        ];
        foreach (var (type, payload, description) in changes)
        {
            await client.OkAsync(type, payload);
            var newest = (await client.ChangesAsync(id))[0];
            Assert.Contains(description, newest.Description);
            Assert.Equal("Kai", newest.OperatorName);

            Assert.Equal(untouched, await DescribeAsync(harness, await client.UndoNewestAsync(id)));
        }
    }

    [Fact]
    public async Task Undo_IsRefusedWhenSomethingChangedSinceTheListWasLoaded()
    {
        await using var harness = await EventHarness.StartAsync();
        var client = await harness.ConnectOperatorAsync();
        var state = await client.StartAsync();
        var id = state.Tournament.Id;
        state = await client.ScoreAsync(state, state.Matches[0], 4, 0);
        var stale = (await client.ChangesAsync(id))[0].Id;
        state = await client.ScoreAsync(state, state.Matches[1], 4, 0);

        var error = await client.FailsAsync(SocketMessageTypes.UndoTournamentChange, new { tournamentId = id, changeId = stale });

        Assert.Equal("INVALID_STATE", error.Code);
        Assert.Equal(JsonSerializer.Serialize(state), JsonSerializer.Serialize(await client.StateAsync(id)));
    }

    [Fact]
    public async Task Log_KeepsUndoneChanges_AndRejectedOnesNeverAppear()
    {
        await using var harness = await EventHarness.StartAsync();
        var client = await harness.ConnectOperatorAsync();
        var watcher = harness.Connect();
        var state = await client.StartAsync();
        var match = state.Matches[0];
        await client.ScoreAsync(state, match, 4, 1);
        await client.ScoreAsync(state, match, 1, 4);
        await client.FailsAsync(
            SocketMessageTypes.RecordMatchResult,
            new { tournamentId = state.Tournament.Id, matchId = match.Id, player1Points = 3, player2Points = 3 });

        await client.UndoNewestAsync(state.Tournament.Id);

        var log = await client.ChangesAsync(state.Tournament.Id);
        var (one, two) = (match.Player1.DisplayName, match.Player2!.DisplayName);
        Assert.Equal(
            [
                $"Undid: Corrected {one} 1–4 {two}, was 4–1 (Swiss round 1)",
                $"Corrected {one} 1–4 {two}, was 4–1 (Swiss round 1)",
                $"{one} 4–1 {two} (Swiss round 1)",
                "Started the tournament with 4 bladers"
            ],
            log.Select(change => change.Description));
        Assert.NotNull(log[1].UndoneAt);
        Assert.True(log[2].CanUndo);
        Assert.Equal(
            TournamentChangeTypeValues.ChangeUndone,
            watcher.Received[^1].GetProperty("payload").GetProperty("changeType").GetString());
    }

    [Fact]
    public async Task Undo_IsRefusedOnceTheRoundRewardsAreQueuedForQuackStudio()
    {
        await using var harness = await EventHarness.StartAsync();
        var client = await harness.ConnectOperatorAsync();
        var state = await client.StartAsync(swissRounds: 0, topCut: 4);
        var id = state.Tournament.Id;
        state = await client.ScoreAsync(state, state.Matches[0], 4, 0);
        await client.ScoreAsync(state, state.Matches[1], 4, 0);
        await harness.ExecuteAsync(
            $"""
            INSERT INTO rest_notification_outbox (event_key, endpoint_path, payload_json, created_at, next_attempt_at)
            VALUES ('round-winners:{id}:1', '/roundWinners', '[]', '2026-01-01', '2026-01-01');
            """);
        var changeId = (await client.ChangesAsync(id)).First(change => change.CanUndo).Id;

        var error = await client.FailsAsync(SocketMessageTypes.UndoTournamentChange, new { tournamentId = id, changeId });

        Assert.Contains("rewards", error.Message);
    }

    /// <summary>Everything a screen shows plus every blader's career totals.</summary>
    private static async Task<string> DescribeAsync(EventHarness harness, TournamentSnapshot state)
    {
        var careers = await harness.ScalarAsync<string>(
            """
            SELECT group_concat(player_id || ':' || wins || '-' || losses || ' ' || points_given || '-' || points_received, ', ')
            FROM (SELECT * FROM player_lifetime_stats WHERE wins + losses > 0 ORDER BY player_id)
            UNION ALL SELECT '' LIMIT 1;
            """);
        return JsonSerializer.Serialize(state, new JsonSerializerOptions { WriteIndented = true }) + careers;
    }
}
