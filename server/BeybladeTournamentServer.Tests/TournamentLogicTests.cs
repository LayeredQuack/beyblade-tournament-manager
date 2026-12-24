using Xunit;
using BeybladeTournamentServer.TournamentLogic;

namespace BeybladeTournamentServer.Tests;

public sealed class TournamentLogicTests
{
    private readonly SwissPairingEngine _swiss = new();
    private readonly SingleEliminationBracketEngine _bracket = new();

    [Fact]
    public void SwissRoundOne_GivesOddFieldByeToHighestNumericSeed()
    {
        var players = Enumerable.Range(1, 5)
            .Select(seed => Player(seed, seed))
            .ToArray();

        var matches = _swiss.CreateRoundOne(players);

        var bye = Assert.Single(matches.Where(match => match.IsBye));
        Assert.Equal(5, bye.Player1EntryId);
        Assert.Equal(2, matches.Count(match => !match.IsBye));
    }

    [Fact]
    public void SwissNextRound_PrefersPlayerWithFewestPreviousByes()
    {
        var players = new[]
        {
            Player(1, 1, byes: 1),
            Player(2, 2, byes: 0),
            Player(3, 3, byes: 0)
        };

        var matches = _swiss.CreateNextRound(2, players, new HashSet<OpponentPair>());

        var bye = Assert.Single(matches.Where(match => match.IsBye));
        Assert.Equal(3, bye.Player1EntryId); // lowest-ranked among equally bye-eligible players
    }

    [Fact]
    public void SwissNextRound_AvoidsPriorOpponentWhenAnAlternativeExists()
    {
        var players = new[] { Player(1, 1), Player(2, 2), Player(3, 3), Player(4, 4) };
        var prior = new HashSet<OpponentPair> { OpponentPair.Create(1, 2) };

        var matches = _swiss.CreateNextRound(2, players, prior);

        Assert.DoesNotContain(matches, match => OpponentPair.Create(match.Player1EntryId, match.Player2EntryId ?? 0) == OpponentPair.Create(1, 2));
        Assert.Equal(2, matches.Count);
    }

    [Fact]
    public void SwissNextRound_RevisitsEarlierPairsToAvoidARematchAtTheBottom()
    {
        // Pairing strictly top-down gives 1v2 and forces 3v4 to play again.
        var players = new[] { Player(1, 1), Player(2, 2), Player(3, 3), Player(4, 4) };
        var prior = new HashSet<OpponentPair> { OpponentPair.Create(3, 4) };

        var pairs = _swiss.CreateNextRound(3, players, prior)
            .Select(match => OpponentPair.Create(match.Player1EntryId, match.Player2EntryId!.Value));

        Assert.DoesNotContain(OpponentPair.Create(3, 4), pairs);
    }

    [Fact]
    public void NextKnockoutRound_GivesByeWhenNeighbouringSlotHasNoWinner()
    {
        var matches = _bracket.CreateNextRound(3, new[]
        {
            new CompletedBracketMatch(1, 10, 11),
            new CompletedBracketMatch(3, 30, 31),
            new CompletedBracketMatch(4, 40, 41)
        });

        Assert.Equal(2, matches.Count);
        Assert.Equal((1, 10L, (long?)null, true),
            (matches[0].BracketSlot, matches[0].Player1EntryId, matches[0].Player2EntryId, matches[0].IsBye));
        Assert.Equal((2, 30L, (long?)40L, false),
            (matches[1].BracketSlot, matches[1].Player1EntryId, matches[1].Player2EntryId, matches[1].IsBye));
    }

    [Fact]
    public void SwissNextRound_AllowsRematchWhenNoAlternativePairingExists()
    {
        var players = new[] { Player(1, 1), Player(2, 2) };
        var prior = new HashSet<OpponentPair> { OpponentPair.Create(1, 2) };

        var match = Assert.Single(_swiss.CreateNextRound(2, players, prior));

        Assert.Equal(OpponentPair.Create(1, 2), OpponentPair.Create(match.Player1EntryId, match.Player2EntryId!.Value));
    }

    [Fact]
    public void OpeningBracket_UsesStandardSeedOrderAndPreservesByeSlots()
    {
        var matches = _bracket.CreateOpeningRound(new long[] { 10, 20, 30, 40, 50, 60 });

        Assert.Equal(4, matches.Count);
        Assert.Equal((10L, (long?)null), (matches[0].Player1EntryId, matches[0].Player2EntryId));
        Assert.True(matches[0].IsBye);
        Assert.Equal(1, matches[0].BracketSlot);
        Assert.Equal(2, matches[1].BracketSlot);
    }

    [Fact]
    public void ThirdPlaceMatch_RequiresTwoSemifinalLosers()
    {
        var semifinals = new[]
        {
            new CompletedBracketMatch(1, 10, 20),
            new CompletedBracketMatch(2, 30, 40)
        };

        var match = _bracket.CreateThirdPlaceMatch(3, semifinals);

        Assert.Equal(20, match.Player1EntryId);
        Assert.Equal(40, match.Player2EntryId);
        Assert.Equal("ThirdPlace", match.Stage);
    }

    [Fact]
    public void DroppedSides_PromoteActiveOpponentAndPreserveBracketIdentity()
    {
        var planned = new PlannedMatch(
            Stage: "TopCut",
            RoundNumber: 3,
            BracketSlot: 7,
            Player1EntryId: 20,
            Player2EntryId: 10,
            IsBye: false);

        var resolved = Assert.Single(
            AutomaticByeHandler.CollapseDroppedSides(
                new[] { planned },
                new HashSet<long> { 20 }));

        Assert.Equal("TopCut", resolved.Stage);
        Assert.Equal(3, resolved.RoundNumber);
        Assert.Equal(7, resolved.BracketSlot);
        Assert.Equal(10, resolved.Player1EntryId);
        Assert.Null(resolved.Player2EntryId);
        Assert.True(resolved.IsBye);
    }

    [Fact]
    public void DroppedSides_CollapseToByeOrRemoveDoubleDrop()
    {
        var planned = new[]
        {
            new PlannedMatch("TopCut", 1, 1, 10, 20, false),
            new PlannedMatch("TopCut", 1, 2, 30, 40, false)
        };
        var result = AutomaticByeHandler.CollapseDroppedSides(planned, new HashSet<long> { 20, 30, 40 });

        var bye = Assert.Single(result);
        Assert.Equal(10, bye.Player1EntryId);
        Assert.Null(bye.Player2EntryId);
        Assert.True(bye.IsBye);
    }

    private static TournamentPlayerState Player(long id, int seed, int byes = 0) =>
        new(id, seed, Wins: 0, Losses: 0, Byes: byes, PointsGiven: 0, PointsReceived: 0, IsEliminated: false);
}
