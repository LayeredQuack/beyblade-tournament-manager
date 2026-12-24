namespace BeybladeTournamentServer.Realtime;

public delegate Task<SocketReply> SocketMessageHandler(SocketRequest request, CancellationToken cancellationToken);

/// <summary>
/// A group of related message handlers, listed by message type. To support a new message, add
/// its type to <c>SocketMessageTypes</c> and one entry here. Handlers never touch the socket:
/// they return a <see cref="SocketReply"/> and throw to report a problem.
/// </summary>
public interface ISocketMessageModule
{
    IReadOnlyDictionary<string, SocketMessageHandler> Handlers { get; }

    /// <summary>Messages anyone may send. Everything not listed here needs a logged-in operator.</summary>
    IReadOnlySet<string> PublicMessages => new HashSet<string>();
}
