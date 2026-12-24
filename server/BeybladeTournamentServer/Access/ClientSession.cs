namespace BeybladeTournamentServer.Access;

/// <summary>Who is on the other end of one connection.</summary>
/// <param name="address">Used to slow down PIN guessing.</param>
/// <param name="isHostComputer">The browser runs on the computer that runs the server.</param>
public sealed class ClientSession(Guid connectionId, string address, bool isHostComputer)
{
    public Guid ConnectionId { get; } = connectionId;

    public string Address { get; } = address;

    public bool IsHostComputer { get; } = isHostComputer;

    /// <summary>Set once this connection has logged in. Only <see cref="OperatorAccess"/> knows if it is still valid.</summary>
    public string? OperatorToken { get; set; }
}
