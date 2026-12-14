using System;

namespace BeybladeTournamentServer.SocketMessage;

/// <summary>
/// Common WebSocket JSON envelope used for both client requests
/// and server responses/events.
/// </summary>
/// <typeparam name="TPayload">The message-specific data payload.</typeparam>
public sealed record SocketEnvelope<TPayload>(
    string Type,
    Guid? RequestId,
    TPayload Payload);