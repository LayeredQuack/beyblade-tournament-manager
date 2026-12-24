using BeybladeTournamentServer.SocketMessage;
using BeybladeTournamentServer.TournamentLogic;
using Xunit;

namespace BeybladeTournamentServer.Tests;

public sealed class StadiumTests
{
    [Fact]
    public void FreeStadiumGoesToTheNextMatch_AndRunningMatchesStayWhereTheyAre()
    {
        var assigned = MatchQueue.Assign([Swiss(1, 3), Swiss(2, null), Swiss(3, 1), Swiss(4, null)], stadiumCount: 3);

        Assert.Equal([3, 2, 1, null], new[] { 1, 2, 3, 4 }.Select(id => assigned[id]));
    }

    [Fact]
    public void FinalWaitsForTheThirdPlaceMatch_EvenWithAFreeStadium()
    {
        var final = new OpenMatch(1, MatchStageValues.TopCut, 3, 1, null);
        var third = new OpenMatch(2, MatchStageValues.ThirdPlace, 3, 1, null);

        Assert.Equal((null, 1), (MatchQueue.Assign([final, third], 2)[1], MatchQueue.Assign([final, third], 2)[2]));
        Assert.Equal(1, MatchQueue.Assign([final], 2)[1]);
    }

    [Theory]
    [InlineData(12, 3, 8, true, 1)]
    [InlineData(12, 3, 8, true, 3)]
    [InlineData(7, 2, 5, false, 2)]
    [InlineData(4, 1, 4, true, 32)]
    public async Task WholeEvent_AlwaysHasSomethingToPlay_AndNeverDoubleBooksAStadium(
        int players, int swissRounds, int topCut, bool thirdPlace, int stadiums)
    {
        await using var harness = await EventHarness.StartAsync();
        var client = await harness.ConnectOperatorAsync();
        var state = await client.StartAsync(players, swissRounds, topCut, thirdPlace, stadiums);

        while (state.Tournament.Status != TournamentStatusValues.Completed)
        {
            var open = state.Matches.Where(match => !match.IsCompleted).ToList();
            var playing = open.Where(match => match.Stadium is not null).ToList();
            var waiting = open.Where(match => match.Stadium is null).ToList();
            Assert.NotEmpty(playing);
            Assert.Equal(playing.Count, playing.Select(match => match.Stadium).Distinct().Count());
            Assert.All(playing, match => Assert.InRange(match.Stadium!.Value, 1, stadiums));
            Assert.All(playing, match => Assert.Null(match.QueuePosition));
            Assert.Equal(Enumerable.Range(1, waiting.Count), waiting.Select(match => match.QueuePosition!.Value).Order());

            state = await client.ScoreAsync(state, playing[^1], 4, 2);
        }

        Assert.All(state.Matches, match => Assert.Null(match.QueuePosition));
    }

    [Fact]
    public async Task StadiumCount_CanChangeDuringTheEvent()
    {
        await using var harness = await EventHarness.StartAsync();
        var client = await harness.ConnectOperatorAsync();
        var state = await client.StartAsync(players: 8);
        Assert.Equal(1, Playing(state));

        Assert.Equal(3, Playing(await SetStadiumsAsync(3)));
        Assert.Equal(3, Playing(await SetStadiumsAsync(null)));
        Assert.Equal(2, Playing(await SetStadiumsAsync(2)));
        foreach (var stadiumCount in new[] { 0, 33 })
        {
            Assert.Equal("VALIDATION_ERROR", (await client.FailsAsync(SocketMessageTypes.UpdateTournament, Settings(stadiumCount))).Code);
        }

        object Settings(int? stadiumCount) => new
        {
            tournamentId = state.Tournament.Id,
            name = "Cup",
            swissRoundsTotal = 2,
            topCutSize = 2,
            includeThirdPlaceMatch = false,
            stadiumCount
        };
        async Task<TournamentSnapshot> SetStadiumsAsync(int? stadiumCount) =>
            (await client.OkAsync<TournamentStateResponsePayload>(
                SocketMessageTypes.UpdateTournament, Settings(stadiumCount))).Tournament;
    }

    private static int Playing(TournamentSnapshot state) =>
        state.Matches.Count(match => !match.IsCompleted && match.Stadium is not null);

    private static OpenMatch Swiss(int id, int? stadium) => new(id, MatchStageValues.Swiss, 1, id, stadium);
}
