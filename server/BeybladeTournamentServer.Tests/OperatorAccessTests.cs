using System.Text.Json;
using BeybladeTournamentServer.Access;
using BeybladeTournamentServer.Realtime;
using BeybladeTournamentServer.SocketMessage;
using Xunit;

namespace BeybladeTournamentServer.Tests;

public sealed class OperatorAccessTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private readonly Clock _clock = new();
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"operator-{Guid.NewGuid():N}.json");

    private OperatorAccess Open() => new(_file, _clock);

    [Fact]
    public void Login_SurvivesARestart_AndEndsWithLogoutOrAfterThirtyDays()
    {
        var token = Open().SetPin("2468", "Kai").Token;
        Assert.Equal("Kai", Open().FindOperator(token));

        _clock.Now += TimeSpan.FromDays(31);
        Assert.Null(Open().FindOperator(token));

        var access = Open();
        var second = access.LogIn("2468", " ", "a").Token;
        Assert.Equal("Operator", access.FindOperator(second));
        access.LogOut(second);
        Assert.Null(access.FindOperator(second));
        File.Delete(_file);
    }

    [Fact]
    public void SavedFile_ContainsNeitherThePinNorTheToken()
    {
        var token = Open().SetPin("24681357", null).Token;

        var saved = File.ReadAllText(_file);
        Assert.DoesNotContain("24681357", saved);
        Assert.DoesNotContain(token, saved);
        File.Delete(_file);
    }

    [Theory]
    [InlineData("123")]
    [InlineData("1234567890123")]
    [InlineData("12a4")]
    [InlineData("١٢٣٤")]
    [InlineData(null)]
    public void SetPin_RejectsAnythingButFourToTwelveDigits(string? pin) =>
        Assert.Throws<ArgumentException>(() => Open().SetPin(pin, null));

    [Fact]
    public void WrongPins_BlockOnlyThatDevice_ForLongerEachTime()
    {
        var access = Open();
        access.SetPin("2468", null);
        for (var i = 0; i < 5; i++) Assert.Throws<InvalidOperationException>(() => access.LogIn("0000", null, "guesser"));

        // Even the right PIN has to wait now, but not on the operator's own device.
        Assert.Contains("30 seconds", Assert.Throws<InvalidOperationException>(() => access.LogIn("2468", null, "guesser")).Message);
        access.LogIn("2468", null, "operator");

        _clock.Now += TimeSpan.FromSeconds(31);
        Assert.Contains("60 seconds", Assert.Throws<InvalidOperationException>(() => access.LogIn("0000", null, "guesser")).Message);
        _clock.Now += TimeSpan.FromSeconds(61);
        access.LogIn("2468", null, "guesser");
        File.Delete(_file);
    }

    [Fact]
    public async Task Player_CanLookAtEverything_ButChangeNothing()
    {
        await using var harness = await EventHarness.StartAsync();
        var operatorClient = await harness.ConnectOperatorAsync();
        var state = await operatorClient.StartAsync();
        var player = harness.Connect();
        var tournamentId = state.Tournament.Id;

        string[] open =
        [
            SocketMessageTypes.GetActiveTournaments, SocketMessageTypes.GetPastTournaments, SocketMessageTypes.GetTournament,
            SocketMessageTypes.GetNextMatch, SocketMessageTypes.GetPlayers, SocketMessageTypes.GetBladerProfile,
            SocketMessageTypes.OperatorLogin, SocketMessageTypes.OperatorResume, SocketMessageTypes.OperatorLogout,
            SocketMessageTypes.SetOperatorPin
        ];
        var modules = harness.Get<IEnumerable<ISocketMessageModule>>().ToList();
        Assert.Equal(open.Order(), modules.SelectMany(module => module.PublicMessages).Order());

        // Every other message, including any added later, must be refused before it is even read.
        foreach (var type in modules.SelectMany(module => module.Handlers.Keys).Except(open))
        {
            Assert.Equal("OPERATOR_ONLY", (await player.FailsAsync(type, new { tournamentId })).Code);
        }

        await player.OkAsync(SocketMessageTypes.GetTournament, new { tournamentId });
        Assert.Equal(
            JsonSerializer.Serialize(state), JsonSerializer.Serialize(await operatorClient.StateAsync(tournamentId)));
    }

    [Fact]
    public async Task Player_NeverSeesContactDetailsOrDeactivatedBladers()
    {
        await using var harness = await EventHarness.StartAsync();
        var operatorClient = await harness.ConnectOperatorAsync();
        await operatorClient.StartAsync();
        await harness.ExecuteAsync("UPDATE players SET contact_info = '555-010' || id; UPDATE players SET is_disabled = 1 WHERE display_name = 'Blader 4';");
        var player = harness.Connect();

        var seen = await player.OkAsync<PlayersLoadedResponsePayload>(SocketMessageTypes.GetPlayers, new { limit = 50 });
        Assert.Equal(3, seen.Players.Count);
        await player.OkAsync(SocketMessageTypes.GetPlayers, new { limit = 50, isDisabled = true });
        await player.OkAsync(SocketMessageTypes.GetBladerProfile, new { playerId = seen.Players[0].Player.Id });
        Assert.DoesNotContain(player.Received, message => message.ToString().Contains("555-010") || message.ToString().Contains("Blader 4"));

        var full = await operatorClient.OkAsync<PlayersLoadedResponsePayload>(SocketMessageTypes.GetPlayers, new { limit = 50 });
        Assert.Contains(full.Players, item => item.Player.ContactInfo == "555-0101");
    }

    [Fact]
    public async Task FirstPin_CanOnlyBeSetOnTheHostComputer()
    {
        await using var harness = await EventHarness.StartAsync();
        var phone = harness.Connect();
        Assert.Equal("OPERATOR_ONLY", (await phone.FailsAsync(SocketMessageTypes.SetOperatorPin, new { pin = "1111" })).Code);
        Assert.Equal("INVALID_STATE", (await phone.FailsAsync(SocketMessageTypes.OperatorLogin, new { pin = "1111" })).Code);

        await harness.ConnectOperatorAsync("2468");
        await phone.OkAsync(SocketMessageTypes.OperatorLogin, new { pin = "2468", name = "Hana" });
        await phone.OkAsync(SocketMessageTypes.GetBackups, new { });
    }

    [Fact]
    public async Task ChangingThePin_LogsEveryoneElseOut_AndTellsThem()
    {
        await using var harness = await EventHarness.StartAsync();
        var first = await harness.ConnectOperatorAsync("2468");
        var second = harness.Connect();
        await second.OkAsync(SocketMessageTypes.OperatorLogin, new { pin = "2468" });

        await first.OkAsync(SocketMessageTypes.SetOperatorPin, new { pin = "1357" });

        Assert.Contains(second.Received, message => message.GetProperty("type").GetString() == SocketMessageTypes.AccessChanged);
        Assert.Equal("OPERATOR_ONLY", (await second.FailsAsync(SocketMessageTypes.GetBackups, new { })).Code);
        await first.OkAsync(SocketMessageTypes.GetBackups, new { });
    }

    [Fact]
    public async Task Resume_LogsAReconnectingOperatorBackIn_AndRefusesAnUnknownToken()
    {
        await using var harness = await EventHarness.StartAsync();
        var before = await harness.ConnectOperatorAsync(name: "Kai");
        var after = harness.Connect();

        var refused = await after.OkAsync<AccessStateResponsePayload>(SocketMessageTypes.OperatorResume, new { token = "nope" });
        Assert.False(refused.IsOperator);
        var resumed = await after.OkAsync<AccessStateResponsePayload>(
            SocketMessageTypes.OperatorResume, new { token = before.Session.OperatorToken });
        Assert.Equal((true, "Kai"), (resumed.IsOperator, resumed.OperatorName));
    }
}
