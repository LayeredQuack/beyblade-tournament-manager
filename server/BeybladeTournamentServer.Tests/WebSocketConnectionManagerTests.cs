using System.Net.WebSockets;
using System.Text;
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

    private sealed class RecordingWebSocket : WebSocket
    {
        private WebSocketState _state = WebSocketState.Open;
        public List<string> Messages { get; } = [];
        public override WebSocketCloseStatus? CloseStatus => null;
        public override string? CloseStatusDescription => null;
        public override WebSocketState State => _state;
        public override string? SubProtocol => null;

        public override void Abort() => _state = WebSocketState.Aborted;
        public override void Dispose() => _state = WebSocketState.Closed;

        public override Task CloseAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken)
        {
            _state = WebSocketState.Closed;
            return Task.CompletedTask;
        }

        public override Task CloseOutputAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken)
        {
            _state = WebSocketState.Closed;
            return Task.CompletedTask;
        }

        public override Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> buffer, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public override Task SendAsync(ArraySegment<byte> buffer, WebSocketMessageType messageType, bool endOfMessage, CancellationToken cancellationToken)
        {
            Messages.Add(Encoding.UTF8.GetString(buffer.Array!, buffer.Offset, buffer.Count));
            return Task.CompletedTask;
        }
    }
}
