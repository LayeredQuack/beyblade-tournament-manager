namespace BeybladeTournamentServer.SocketMessage;

/// <summary>
/// Allowed tournament status values sent over the WebSocket.
/// These values align with the current database status approach.
/// </summary>
public static class TournamentStatusValues
{
    public const string Swiss = "Swiss";
    public const string TopCut = "TopCut";
    public const string Completed = "Completed";
}

/// <summary>
/// Allowed match-stage values sent over the WebSocket.
/// </summary>
public static class MatchStageValues
{
    public const string Swiss = "Swiss";
    public const string Quarterfinal = "Quarterfinal";
    public const string Semifinal = "Semifinal";
    public const string Final = "Final";
    public const string ThirdPlace = "ThirdPlace";
    public const string TopCut = "TopCut";
}

/// <summary>
/// Possible outcomes when the client asks for the next available match.
/// </summary>
public static class NextMatchStatusValues
{
    public const string MatchAvailable = "match-available";
    public const string RoundComplete = "round-complete";
    public const string NextRoundRequired = "next-round-required";
    public const string TopCutRequired = "top-cut-required";
    public const string TournamentCompleted = "tournament-completed";
}

/// <summary>
/// Reasons included in an unsolicited tournament-changed broadcast.
/// </summary>
public static class TournamentChangeTypeValues
{
    public const string TournamentCreated = "tournament-created";
    public const string MatchResultRecorded = "match-result-recorded";
    public const string RoundGenerated = "round-generated";
    public const string TopCutStarted = "top-cut-started";
    public const string TournamentCompleted = "tournament-completed";
    public const string TournamentUpdated = "tournament-updated";
    public const string MatchBeybladesUpdated = "match-beyblades-updated";
    public const string PlayerDropped = "player-dropped";
    public const string PlayerSwapped = "player-swapped";
    public const string ChangeUndone = "change-undone";
}