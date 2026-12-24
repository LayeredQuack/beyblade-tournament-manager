using BeybladeTournamentServer.Access;
using BeybladeTournamentServer.Services;
using BeybladeTournamentServer.SocketMessage;

namespace BeybladeTournamentServer.Realtime;

/// <summary>Messages about the player directory.</summary>
public sealed class PlayerMessages : ISocketMessageModule
{
    private readonly PlayerDirectoryService _directory;
    private readonly BladerProfileService _profiles;
    private readonly OperatorAccess _access;

    public PlayerMessages(PlayerDirectoryService directory, BladerProfileService profiles, OperatorAccess access)
    {
        _directory = directory;
        _profiles = profiles;
        _access = access;
        Handlers = new Dictionary<string, SocketMessageHandler>
        {
            [SocketMessageTypes.GetPlayers] = GetAllAsync,
            [SocketMessageTypes.GetBladerProfile] = GetProfileAsync,
            [SocketMessageTypes.CreatePlayer] = CreateAsync,
            [SocketMessageTypes.UpdatePlayer] = UpdateAsync,
            [SocketMessageTypes.SetPlayerDisabled] = SetDisabledAsync
        };
    }

    public IReadOnlyDictionary<string, SocketMessageHandler> Handlers { get; }

    public IReadOnlySet<string> PublicMessages { get; } = new HashSet<string>
    {
        SocketMessageTypes.GetPlayers,
        SocketMessageTypes.GetBladerProfile
    };

    /// <summary>Phone numbers and deactivated bladers are for the operator only.</summary>
    private async Task<SocketReply> GetAllAsync(SocketRequest request, CancellationToken cancellationToken)
    {
        var query = request.Read<GetPlayersRequestPayload>();
        if (_access.FindOperator(request.Client.OperatorToken) is not null)
        {
            return new SocketReply(SocketMessageTypes.PlayersLoaded, await _directory.GetPlayersAsync(query, cancellationToken));
        }

        var loaded = await _directory.GetPlayersAsync(query with { IsDisabled = false }, cancellationToken);
        return new SocketReply(
            SocketMessageTypes.PlayersLoaded,
            loaded with
            {
                Players = loaded.Players
                    .Select(item => item with { Player = item.Player with { ContactInfo = null } })
                    .ToList()
            });
    }

    private async Task<SocketReply> GetProfileAsync(SocketRequest request, CancellationToken cancellationToken) =>
        new(
            SocketMessageTypes.BladerProfileLoaded,
            await _profiles.GetAsync(request.Read<GetBladerProfileRequestPayload>().PlayerId, cancellationToken));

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
