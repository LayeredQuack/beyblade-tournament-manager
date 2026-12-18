using BeybladeTournamentServer.SocketMessage;

namespace BeybladeTournamentServer.TournamentLogic;

public enum TournamentStartMode
{
    SwissOnly,
    SwissThenTopCut,
    SingleElimination
}

public sealed record TournamentFormat(
    TournamentStartMode StartMode,
    int SwissRounds,
    int TopCutSize,
    bool IncludeThirdPlaceMatch,
    int PlayerCount);

public sealed class TournamentFormatPlanner
{
    public TournamentFormat CreateFormat(StartTournamentRequestPayload message)
    {
        ArgumentNullException.ThrowIfNull(message);

        var playerCount = message.Players?.Count ?? 0;

        if (string.IsNullOrWhiteSpace(message.Name))
        {
            throw new InvalidOperationException(
                "Tournament name is required.");
        }

        if (playerCount < 2)
        {
            throw new InvalidOperationException(
                "A tournament requires at least two players.");
        }

        if (message.SwissRoundsTotal < 0)
        {
            throw new InvalidOperationException(
                "Swiss rounds cannot be negative.");
        }

        if (message.TopCutSize < 0)
        {
            throw new InvalidOperationException(
                "Top cut size cannot be negative.");
        }

        if (message.SwissRoundsTotal == 0)
        {
            return CreateSingleEliminationFormat(message, playerCount);
        }

        return CreateSwissFormat(message, playerCount);
    }

    private static TournamentFormat CreateSwissFormat(
        StartTournamentRequestPayload message,
        int playerCount)
    {
        if (message.TopCutSize > playerCount)
        {
            throw new InvalidOperationException(
                "Top cut size cannot exceed the number of tournament players.");
        }

        if (message.TopCutSize == 1)
        {
            throw new InvalidOperationException(
                "Top cut size must be zero or at least two.");
        }

        var mode = message.TopCutSize == 0
            ? TournamentStartMode.SwissOnly
            : TournamentStartMode.SwissThenTopCut;

        return new TournamentFormat(
            StartMode: mode,
            SwissRounds: message.SwissRoundsTotal,
            TopCutSize: message.TopCutSize,
            IncludeThirdPlaceMatch: message.IncludeThirdPlaceMatch,
            PlayerCount: playerCount);
    }

    private static TournamentFormat CreateSingleEliminationFormat(
        StartTournamentRequestPayload message,
        int playerCount)
    {
        if (message.TopCutSize < 2)
        {
            throw new InvalidOperationException(
                "A direct single-elimination tournament requires a top cut size of at least two.");
        }

        // With no Swiss rounds, there is no tournament record from which to
        // qualify a smaller top cut. Therefore, all submitted players enter
        // the direct-elimination bracket.
        if (message.TopCutSize != playerCount)
        {
            throw new InvalidOperationException(
                "When swissRoundsTotal is zero, topCutSize must equal the number of players.");
        }

        return new TournamentFormat(
            StartMode: TournamentStartMode.SingleElimination,
            SwissRounds: 0,
            TopCutSize: playerCount,
            IncludeThirdPlaceMatch: message.IncludeThirdPlaceMatch,
            PlayerCount: playerCount);
    }
}