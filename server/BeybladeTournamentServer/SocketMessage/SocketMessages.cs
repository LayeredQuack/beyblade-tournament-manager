using System.Text.Json.Serialization;

namespace BeybladeTournamentServer.SocketMessage;

public sealed record SocketEnvelope(
    [property: JsonPropertyName("type")] string Type
);

public sealed record PlayerDraftDto(
    [property: JsonPropertyName("username")] string Username,
    [property: JsonPropertyName("displayName")] string DisplayName
);

public sealed record StartTournamentMessage(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("tournamentName")] string TournamentName,
    [property: JsonPropertyName("swissRounds")] int SwissRounds,
    [property: JsonPropertyName("topCutSize")] int TopCutSize,
    [property: JsonPropertyName("players")] List<PlayerDraftDto> Players,
    [property: JsonPropertyName("includeThirdPlaceMatch")] bool IncludeThirdPlaceMatch = false
);

public sealed record CreatedTournamentResult(
    int TournamentId,
    string TournamentName,
    int SwissRounds,
    int TopCutSize,
    int PlayerCount
);