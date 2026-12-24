using BeybladeTournamentServer.Integration;
using BeybladeTournamentServer.SocketMessage;

namespace BeybladeTournamentServer.Realtime;

/// <summary>Where QuackStudio notifications are sent.</summary>
public sealed class RestTargetMessages : ISocketMessageModule
{
    private readonly RestTargetSettingsService _settings;

    public RestTargetMessages(RestTargetSettingsService settings)
    {
        _settings = settings;
        Handlers = new Dictionary<string, SocketMessageHandler>
        {
            [SocketMessageTypes.SetRestTarget] = SetAsync
        };
    }

    public IReadOnlyDictionary<string, SocketMessageHandler> Handlers { get; }

    private Task<SocketReply> SetAsync(SocketRequest request, CancellationToken cancellationToken)
    {
        var payload = request.Read<SetRestTargetRequestPayload>();
        var updated = _settings.Update(payload.Ip, payload.Port);
        return Task.FromResult(new SocketReply(
            SocketMessageTypes.RestTargetUpdated,
            new RestTargetUpdatedResponsePayload(updated.Ip, updated.Port)));
    }
}
