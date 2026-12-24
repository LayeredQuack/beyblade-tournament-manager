using System.Text.Json;
using BeybladeTournamentServer.Access;
using BeybladeTournamentServer.Realtime;
using BeybladeTournamentServer.Services;
using BeybladeTournamentServer.SocketMessage;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BeybladeTournamentServer.Tests;

public sealed class SocketMessageRouterTests
{
    private static readonly TournamentSnapshot Snapshot = new(
        new TournamentSummary(7, "Cup", TournamentStatusValues.Swiss, 3, 1, 8, 12, DateTimeOffset.UnixEpoch, null), [], [], []);

    [Fact]
    public async Task Reply_GoesToTheSender_AndTheChangeGoesToEveryoneElse()
    {
        var router = new Harness(("save", (_, _) => Task.FromResult(SocketReply.State(Snapshot, "saved"))));
        var requestId = Guid.NewGuid();

        await router.SendAsync($$"""{"type":"SAVE","requestId":"{{requestId}}","payload":{} }""");

        var reply = Assert.Single(router.Sender.Messages.Select(Parse));
        Assert.Equal(SocketMessageTypes.TournamentState, reply.GetProperty("type").GetString());
        Assert.Equal(requestId, reply.GetProperty("requestId").GetGuid());
        var broadcast = Assert.Single(router.Spectator.Messages.Select(Parse));
        Assert.Equal(SocketMessageTypes.TournamentChanged, broadcast.GetProperty("type").GetString());
        Assert.Equal(JsonValueKind.Null, broadcast.GetProperty("requestId").ValueKind);
        Assert.Equal("saved", broadcast.GetProperty("payload").GetProperty("changeType").GetString());
    }

    public static TheoryData<Exception, string, string> Failures => new()
    {
        { new KeyNotFoundException("gone"), "NOT_FOUND", "gone" },
        { new ArgumentException("bad score"), "VALIDATION_ERROR", "bad score" },
        { new InvalidOperationException("too late"), "INVALID_STATE", "too late" },
        { new IOException("disk path"), "INTERNAL_ERROR", "Failed to process tournament request." }
    };

    [Theory]
    [MemberData(nameof(Failures))]
    public async Task Failure_IsReportedOnlyToTheSender_WithTheRequestId(Exception failure, string code, string message)
    {
        var router = new Harness(("save", (_, _) => Task.FromException<SocketReply>(failure)));
        var requestId = Guid.NewGuid();

        await router.SendAsync($$"""{"type":"save","requestId":"{{requestId}}","payload":{} }""");

        var reply = Assert.Single(router.Sender.Messages.Select(Parse));
        Assert.Equal(SocketMessageTypes.Error, reply.GetProperty("type").GetString());
        Assert.Equal(requestId, reply.GetProperty("requestId").GetGuid());
        Assert.Equal(code, reply.GetProperty("payload").GetProperty("code").GetString());
        Assert.Equal(message, reply.GetProperty("payload").GetProperty("message").GetString());
        Assert.Empty(router.Spectator.Messages);
    }

    [Theory]
    [InlineData("{oops", "INVALID_JSON")]
    [InlineData("42", "INVALID_JSON")]
    [InlineData("null", "UNSUPPORTED_MESSAGE_TYPE")]
    [InlineData("{}", "UNSUPPORTED_MESSAGE_TYPE")]
    [InlineData("""{"type":"unknown"}""", "UNSUPPORTED_MESSAGE_TYPE")]
    public async Task UnreadableMessage_GetsAnErrorReply(string message, string code)
    {
        var router = new Harness();

        await router.SendAsync(message);

        var reply = Assert.Single(router.Sender.Messages.Select(Parse));
        Assert.Equal(code, reply.GetProperty("payload").GetProperty("code").GetString());
    }

    [Fact]
    public async Task Requests_AreHandledOneAtATime()
    {
        var release = new TaskCompletionSource();
        var started = 0;
        var router = new Harness(("save", async (_, _) =>
        {
            Interlocked.Increment(ref started);
            await release.Task;
            return SocketReply.State(Snapshot);
        }));

        var first = router.SendAsync("""{"type":"save"}""");
        var second = router.SendAsync("""{"type":"save"}""");
        Assert.Equal(1, started);

        release.SetResult();
        await Task.WhenAll(first, second);
        Assert.Equal(2, started);
    }

    [Theory]
    [InlineData("""{"type":"x","payload":{"tournamentId":5}}""", 5)]
    [InlineData("""{"type":"x","tournamentId":"6"}""", 6)]
    [InlineData("""{"type":"x","payload":{}}""", 0)]
    public void Request_FindsTheTournamentIdInThePayloadOrTheEnvelope(string message, long expected) =>
        Assert.Equal(expected, SocketRequest.Parse(message, new ClientSession(Guid.NewGuid(), "test", false)).ReadTournamentId());

    private static JsonElement Parse(string message) => JsonDocument.Parse(message).RootElement;

    private sealed class Harness
    {
        private readonly SocketMessageRouter _router;
        private readonly ClientSession _sender;

        public Harness(params (string Type, SocketMessageHandler Handler)[] handlers)
        {
            var connections = new WebSocketConnectionManager(NullLogger<WebSocketConnectionManager>.Instance);
            var access = new OperatorAccess(Path.Combine(Path.GetTempPath(), $"operator-{Guid.NewGuid():N}.json"), TimeProvider.System);
            _sender = new ClientSession(connections.Register(Sender), "test", false) { OperatorToken = access.SetPin("1234", null).Token };
            connections.Register(Spectator);
            _router = new SocketMessageRouter(
                [new Module(handlers.ToDictionary(item => item.Type, item => item.Handler))],
                access,
                connections,
                new TournamentBroadcaster(connections),
                NullLogger<SocketMessageRouter>.Instance);
        }

        public RecordingWebSocket Sender { get; } = new();
        public RecordingWebSocket Spectator { get; } = new();

        public Task SendAsync(string message) =>
            _router.RouteAsync(_sender, message, CancellationToken.None, CancellationToken.None);
    }

    private sealed record Module(IReadOnlyDictionary<string, SocketMessageHandler> Handlers) : ISocketMessageModule;
}
