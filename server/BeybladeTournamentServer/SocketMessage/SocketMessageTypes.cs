namespace BeybladeTournamentServer.SocketMessage;

/// <summary>
/// Canonical WebSocket message names.
/// Keep WebSocket message strings centralized here rather than
/// scattering raw string literals throughout the server.
/// </summary>
public static class SocketMessageTypes
{
    // Client-to-server requests.
    public const string StartTournament = "start-tournament";
    public const string SetRestTarget = "set-rest-target";

    public const string GetPlayers = "get-players";
    public const string CreatePlayer = "create-player";
    public const string UpdatePlayer = "update-player";
    public const string SetPlayerDisabled = "set-player-disabled";

    public const string GetPastTournaments = "get-past-tournaments";
    public const string GetActiveTournaments = "get-active-tournaments";
    public const string GetTournament = "get-tournament";

    public const string RecordMatchResult = "record-match-result";
    public const string UpdateMatchBeyblades = "update-match-beyblades";
    public const string GetNextMatch = "get-next-match";
    public const string GenerateNextRound = "generate-next-round";

    public const string UpdateTournament = "update-tournament";
    public const string DropTournamentPlayer = "drop-tournament-player";
    public const string SwapTournamentPlayer = "swap-tournament-player";

    public const string GetBladerProfile = "get-blader-profile";

    public const string OperatorLogin = "operator-login";
    public const string OperatorResume = "operator-resume";
    public const string OperatorLogout = "operator-logout";
    public const string SetOperatorPin = "set-operator-pin";

    public const string GetTournamentChanges = "get-tournament-changes";
    public const string UndoTournamentChange = "undo-tournament-change";

    public const string GetBackups = "get-backups";
    public const string CreateBackup = "create-backup";
    public const string RestoreBackup = "restore-backup";

    // Server-to-client responses.
    public const string TournamentCreated = "tournament-created";
    public const string TournamentState = "tournament-state";

    public const string PlayersLoaded = "players-loaded";
    public const string PlayerCreated = "player-created";
    public const string PlayerUpdated = "player-updated";

    public const string PastTournamentsLoaded = "past-tournaments-loaded";
    public const string ActiveTournamentsLoaded = "active-tournaments-loaded";

    public const string NextMatchLoaded = "next-match-loaded";

    public const string BladerProfileLoaded = "blader-profile-loaded";
    public const string AccessState = "access-state";
    public const string OperatorLoggedIn = "operator-logged-in";
    public const string TournamentChangesLoaded = "tournament-changes-loaded";
    public const string BackupsLoaded = "backups-loaded";

    // Server-to-client broadcast events.
    public const string DataRestored = "data-restored";
    /// <summary>The PIN changed: every client asks again what it may do.</summary>
    public const string AccessChanged = "access-changed";
    public const string TournamentChanged = "tournament-changed";

    // Server-to-client error.
    public const string Error = "error";
    public const string ServerVersion = "server-version";
    public const string RestTargetUpdated = "rest-target-updated";
}