using BeybladeTournamentServer.Access;
using BeybladeTournamentServer.Services;
using BeybladeTournamentServer.SocketMessage;

namespace BeybladeTournamentServer.Realtime;

/// <summary>Logging in, the PIN, and backups.</summary>
public sealed class OperatorMessages : ISocketMessageModule
{
    private readonly OperatorAccess _access;
    private readonly BackupService _backups;

    public OperatorMessages(OperatorAccess access, BackupService backups)
    {
        _access = access;
        _backups = backups;
        Handlers = new Dictionary<string, SocketMessageHandler>
        {
            [SocketMessageTypes.OperatorLogin] = LogInAsync,
            [SocketMessageTypes.OperatorResume] = ResumeAsync,
            [SocketMessageTypes.OperatorLogout] = LogOutAsync,
            [SocketMessageTypes.SetOperatorPin] = SetPinAsync,
            [SocketMessageTypes.GetBackups] = GetBackupsAsync,
            [SocketMessageTypes.CreateBackup] = CreateBackupAsync,
            [SocketMessageTypes.RestoreBackup] = RestoreBackupAsync
        };
    }

    public IReadOnlyDictionary<string, SocketMessageHandler> Handlers { get; }

    public IReadOnlySet<string> PublicMessages { get; } = new HashSet<string>
    {
        SocketMessageTypes.OperatorLogin,
        SocketMessageTypes.OperatorResume,
        SocketMessageTypes.OperatorLogout,
        // Checked below: the host computer may set a PIN without knowing the old one.
        SocketMessageTypes.SetOperatorPin
    };

    public static AccessStateResponsePayload Describe(OperatorAccess access, ClientSession client)
    {
        var name = access.FindOperator(client.OperatorToken);
        return new AccessStateResponsePayload(
            IsOperator: name is not null,
            OperatorName: name,
            IsPinSet: access.IsPinSet,
            CanSetPin: client.IsHostComputer || name is not null);
    }

    private Task<SocketReply> LogInAsync(SocketRequest request, CancellationToken cancellationToken)
    {
        var payload = request.Read<OperatorLoginRequestPayload>();
        return LoggedIn(request, _access.LogIn(payload.Pin, payload.Name, request.Client.Address));
    }

    private async Task<SocketReply> SetPinAsync(SocketRequest request, CancellationToken cancellationToken)
    {
        var name = _access.FindOperator(request.Client.OperatorToken);
        if (!request.Client.IsHostComputer && name is null)
        {
            return SocketReply.Error(
                SocketMessageRouter.OperatorOnly, "The PIN can only be set on the computer that runs the server.");
        }

        var payload = request.Read<SetOperatorPinRequestPayload>();
        var login = _access.SetPin(payload.Pin, string.IsNullOrWhiteSpace(payload.Name) ? name : payload.Name);
        return await LoggedIn(request, login) with
        {
            Notice = new Notice(SocketMessageTypes.AccessChanged, new AccessChangedResponsePayload(IsPinSet: true))
        };
    }

    private Task<SocketReply> ResumeAsync(SocketRequest request, CancellationToken cancellationToken)
    {
        request.Client.OperatorToken = request.Read<OperatorResumeRequestPayload>().Token;
        return AccessState(request);
    }

    private Task<SocketReply> LogOutAsync(SocketRequest request, CancellationToken cancellationToken)
    {
        _access.LogOut(request.Client.OperatorToken);
        request.Client.OperatorToken = null;
        return AccessState(request);
    }

    private Task<SocketReply> GetBackupsAsync(SocketRequest request, CancellationToken cancellationToken) =>
        Task.FromResult(BackupList());

    private async Task<SocketReply> CreateBackupAsync(SocketRequest request, CancellationToken cancellationToken)
    {
        await _backups.CreateAsync("Saved by hand", cancellationToken);
        return BackupList();
    }

    private async Task<SocketReply> RestoreBackupAsync(SocketRequest request, CancellationToken cancellationToken)
    {
        var restored = await _backups.RestoreAsync(request.Read<RestoreBackupRequestPayload>().FileName, cancellationToken);
        return BackupList() with
        {
            Notice = new Notice(SocketMessageTypes.DataRestored, new DataRestoredResponsePayload(restored.Label))
        };
    }

    private SocketReply BackupList() => new(SocketMessageTypes.BackupsLoaded, _backups.List());

    private Task<SocketReply> LoggedIn(SocketRequest request, OperatorLogin login)
    {
        request.Client.OperatorToken = login.Token;
        return Task.FromResult(new SocketReply(
            SocketMessageTypes.OperatorLoggedIn,
            new OperatorLoggedInResponsePayload(login.Token, Describe(_access, request.Client))));
    }

    private Task<SocketReply> AccessState(SocketRequest request) =>
        Task.FromResult(new SocketReply(SocketMessageTypes.AccessState, Describe(_access, request.Client)));
}
