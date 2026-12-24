using BeybladeTournamentServer.Services;
using BeybladeTournamentServer.SocketMessage;

namespace BeybladeTournamentServer.Realtime;

/// <summary>Messages about the player directory.</summary>
public sealed class PlayerMessages : ISocketMessageModule
{
    private readonly PlayerDirectoryService _directory;

    public PlayerMessages(PlayerDirectoryService directory)
    {
        _directory = directory;
        Handlers = new Dictionary<string, SocketMessageHandler>
        {
            [SocketMessageTypes.GetPlayers] = GetAllAsync,
            [SocketMessageTypes.CreatePlayer] = CreateAsync,
            [SocketMessageTypes.UpdatePlayer] = UpdateAsync,
            [SocketMessageTypes.SetPlayerDisabled] = SetDisabledAsync
        };
    }

    public IReadOnlyDictionary<string, SocketMessageHandler> Handlers { get; }

    private async Task<SocketReply> GetAllAsync(SocketRequest request, CancellationToken cancellationToken) =>
        new(
            SocketMessageTypes.PlayersLoaded,
            await _directory.GetPlayersAsync(request.Read<GetPlayersRequestPayload>(), cancellationToken));

    private async Task<SocketReply> CreateAsync(SocketRequest request, CancellationToken cancellationToken) =>
        new(
            SocketMessageTypes.PlayerCreated,
            await _directory.CreatePlayerAsync(request.Read<CreatePlayerRequestPayload>(), cancellationToken));

    private async Task<SocketReply> UpdateAsync(SocketRequest request, CancellationToken cancellationToken) =>
        new(
            SocketMessageTypes.PlayerUpdated,
            await _directory.UpdatePlayerAsync(request.Read<UpdatePlayerRequestPayload>(), cancellationToken));

    private async Task<SocketReply> SetDisabledAsync(SocketRequest request, CancellationToken cancellationToken) =>
        new(
            SocketMessageTypes.PlayerUpdated,
            await _directory.SetPlayerDisabledAsync(request.Read<SetPlayerDisabledRequestPayload>(), cancellationToken));
}
