using BeybladeTournamentServer.Models;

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
    public TournamentFormat CreateFormat(StartTournamentMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);

        var playerCount = message.Players?.Count ?? 0;

        if (string.IsNullOrWhiteSpace(message.TournamentName))
        {
            throw new InvalidOperationException(
                "Tournament name is required.");
        }

        if (playerCount < 2)
        {
            throw new InvalidOperationException(
                "A tournament requires at least two players.");
        }

        if (message.SwissRounds < 0)
        {
            throw new InvalidOperationException(
                "Swiss rounds cannot be negative.");
        }

        if (message.TopCutSize < 0)
        {
            throw new InvalidOperationException(
                "Top cut size cannot be negative.");
        }

        if (message.SwissRounds == 0)
        {
            return CreateSingleEliminationFormat(message, playerCount);
        }

        return CreateSwissFormat(message, playerCount);
    }

    private static TournamentFormat CreateSwissFormat(
        StartTournamentMessage message,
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

        if (message.IncludeThirdPlaceMatch && message.TopCutSize < 4)
        {
            throw new InvalidOperationException(
                "A third-place playoff requires a top cut of at least four players.");
        }

        var mode = message.TopCutSize == 0
            ? TournamentStartMode.SwissOnly
            : TournamentStartMode.SwissThenTopCut;

        return new TournamentFormat(
            StartMode: mode,
            SwissRounds: message.SwissRounds,
            TopCutSize: message.TopCutSize,
            IncludeThirdPlaceMatch: message.IncludeThirdPlaceMatch,
            PlayerCount: playerCount);
    }

    private static TournamentFormat CreateSingleEliminationFormat(
        StartTournamentMessage message,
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
                "When swissRounds is zero, topCutSize must equal the number of players.");
        }

        if (message.IncludeThirdPlaceMatch && playerCount < 4)
        {
            throw new InvalidOperationException(
                "A third-place playoff requires at least four players.");
        }

        return new TournamentFormat(
            StartMode: TournamentStartMode.SingleElimination,
            SwissRounds: 0,
            TopCutSize: playerCount,
            IncludeThirdPlaceMatch: message.IncludeThirdPlaceMatch,
            PlayerCount: playerCount);
    }
}