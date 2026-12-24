using BeybladeTournamentServer.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BeybladeTournamentServer.Tests;

public sealed class WebSocketConnectionManagerTests
{
    [Fact]
    public async Task BroadcastAsync_SendsToOtherClientsButExcludesOriginatingClient()
    {
        var manager = new WebSocketConnectionManager(NullLogger<WebSocketConnectionManager>.Instance);
        var originatingSocket = new RecordingWebSocket();
        var otherSocket = new RecordingWebSocket();
        var originatingId = manager.Register(originatingSocket);
        manager.Register(otherSocket);

        await manager.BroadcastAsync("tournament changed", originatingId);

        Assert.Empty(originatingSocket.Messages);
        Assert.Equal(new[] { "tournament changed" }, otherSocket.Messages);
    }

    [Fact]
    public async Task BroadcastAsync_DeliversToAllRemainingOpenClients()
    {
        var manager = new WebSocketConnectionManager(NullLogger<WebSocketConnectionManager>.Instance);
        var first = new RecordingWebSocket();
        var second = new RecordingWebSocket();
        manager.Register(first);
        manager.Register(second);

        await manager.BroadcastAsync("update");

        Assert.Equal(new[] { "update" }, first.Messages);
        Assert.Equal(new[] { "update" }, second.Messages);
    }
}
