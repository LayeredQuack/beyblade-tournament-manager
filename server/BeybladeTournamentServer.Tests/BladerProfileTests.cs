using BeybladeTournamentServer.SocketMessage;
using Xunit;

namespace BeybladeTournamentServer.Tests;

public sealed class BladerProfileTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(0)]
    public async Task Champion_GetsTheTitle_WithAndWithoutATopCut(int topCut)
    {
        await using var harness = await EventHarness.StartAsync();
        var client = await harness.ConnectOperatorAsync();
        await client.PlayAsync(await client.StartAsync(topCut: topCut));
        var history = await client.OkAsync<PastTournamentsLoadedResponsePayload>(SocketMessageTypes.GetPastTournaments, new { });

        var directory = await client.OkAsync<PlayersLoadedResponsePayload>(SocketMessageTypes.GetPlayers, new { limit = 50 });

        var winner = Assert.Single(directory.Players, player => player.Record.TournamentsWon == 1);
        Assert.Equal(Assert.Single(history.Tournaments).ChampionName, winner.Player.DisplayName);
        Assert.Equal(1, directory.Players.Sum(player => player.Record.TournamentsWon));
        var profile = await ProfileAsync(client, winner.Player.Id);
        Assert.True(Assert.Single(profile.Tournaments).IsChampion);
        Assert.Equal(1, profile.Player.Record.TournamentsWon);
    }

    [Fact]
    public async Task Profile_CountsOpponentsAndCombos_ButNotByes()
    {
        await using var harness = await EventHarness.StartAsync();
        var client = await harness.ConnectOperatorAsync();
        var state = await client.StartAsync(players: 3, swissRounds: 1, topCut: 0);
        var match = state.Matches.Single(item => !item.IsBye);
        await client.OkAsync(SocketMessageTypes.UpdateMatchBeyblades, new
        {
            tournamentId = state.Tournament.Id,
            matchId = match.Id,
            entryId = match.Player1.EntryId,
            beyblades = "Dran  Sword 3-60F\n\nHells Scythe 4-60T\ndran sword 3-60f"
        });
        var running = await ProfileAsync(client, match.Player1.PlayerId);
        Assert.Null(Assert.Single(running.Tournaments).Placement);
        Assert.Empty(running.Opponents);

        await client.ScoreAsync(state, match, 5, 2);

        var profile = await ProfileAsync(client, match.Player1.PlayerId);
        var opponent = Assert.Single(profile.Opponents);
        Assert.Equal((match.Player2!.DisplayName, 1, 0, 5, 2),
            (opponent.OpponentName, opponent.Wins, opponent.Losses, opponent.PointsGiven, opponent.PointsReceived));
        Assert.Equal(
            [new ComboRecord("Dran Sword 3-60F", 1, 0), new ComboRecord("Hells Scythe 4-60T", 1, 0)], profile.Combos);
        Assert.Equal(3, Assert.Single(profile.Tournaments).PlayerCount);
        Assert.Equal("NOT_FOUND", (await client.FailsAsync(SocketMessageTypes.GetBladerProfile, new { playerId = 999 })).Code);

        var bye = state.Matches.Single(item => item.IsBye);
        Assert.Empty((await ProfileAsync(client, bye.Player1.PlayerId)).Opponents);
    }

    private static Task<BladerProfileLoadedResponsePayload> ProfileAsync(TestClient client, long playerId) =>
        client.OkAsync<BladerProfileLoadedResponsePayload>(SocketMessageTypes.GetBladerProfile, new { playerId });
}
