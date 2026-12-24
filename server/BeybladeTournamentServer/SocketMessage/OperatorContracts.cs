using System;
using System.Collections.Generic;

namespace BeybladeTournamentServer.SocketMessage;

/// <summary>Payload for: operator-login. The name appears in the change log.</summary>
public sealed record OperatorLoginRequestPayload(string Pin, string? Name = null);

/// <summary>Payload for: operator-resume. Logs a reconnecting operator back in.</summary>
public sealed record OperatorResumeRequestPayload(string Token);

/// <summary>Payload for: set-operator-pin. Only the operator or the host computer may do this.</summary>
public sealed record SetOperatorPinRequestPayload(string Pin, string? Name = null);

/// <summary>Payload for: access-state. What this connection may do.</summary>
public sealed record AccessStateResponsePayload(
    bool IsOperator,
    string? OperatorName,
    bool IsPinSet,
    bool CanSetPin);

/// <summary>Payload for: operator-logged-in. The token is a secret of this browser.</summary>
public sealed record OperatorLoggedInResponsePayload(
    string Token,
    AccessStateResponsePayload Access);

/// <summary>Payload for: access-changed. Clients answer with operator-resume.</summary>
public sealed record AccessChangedResponsePayload(bool IsPinSet);

/// <summary>Payload for: get-tournament-changes</summary>
public sealed record GetTournamentChangesRequestPayload(long TournamentId);

/// <summary>Payload for: undo-tournament-change. Only the newest change that is not undone yet can be undone.</summary>
public sealed record UndoTournamentChangeRequestPayload(long TournamentId, long ChangeId);

/// <summary>One line of the change log.</summary>
public sealed record TournamentChangeEntry(
    long Id,
    DateTimeOffset CreatedAt,
    string OperatorName,
    string Description,
    bool CanUndo,
    DateTimeOffset? UndoneAt,
    string? UndoneBy);

/// <summary>Payload for: tournament-changes-loaded. Newest first.</summary>
public sealed record TournamentChangesLoadedResponsePayload(
    long TournamentId,
    IReadOnlyList<TournamentChangeEntry> Changes);

/// <summary>A saved copy of the whole database.</summary>
public sealed record BackupInfo(
    string FileName,
    string Label,
    DateTimeOffset CreatedAt,
    long SizeBytes);

/// <summary>Payload for: restore-backup</summary>
public sealed record RestoreBackupRequestPayload(string FileName);

/// <summary>Payload for: backups-loaded. Newest first.</summary>
public sealed record BackupsLoadedResponsePayload(
    string Folder,
    IReadOnlyList<BackupInfo> Backups);

/// <summary>Payload for: data-restored. Everything a client has loaded is out of date.</summary>
public sealed record DataRestoredResponsePayload(string Label);
