using BeybladeTournamentServer.SocketMessage;
using BeybladeTournamentServer.TournamentLogic;
using Xunit;

namespace BeybladeTournamentServer.Tests;

/// <summary>The rules for what happens next, tested without a database.</summary>
public sealed class TournamentProgressionTests
{
    private readonly TournamentProgression _progression = new(new SwissPairingEngine(), new SingleEliminationBracketEngine());

    [Fact]
    public void UnfinishedRound_Waits()
    {
        var state = Swiss(players: 4, round: 1, rounds: 3, topCut: 4,
            Played("Swiss", 1, 1, 1, 3), Open("Swiss", 1, 2, 2, 4));

        var wait = Assert.IsType<ProgressionStep.Wait>(_progression.DecideNext(state));

        Assert.Equal("Round 1 still has 1 unfinished match(es).", wait.Reason);
    }

    [Fact]
    public void FinishedSwissRound_StartsTheNextOneWithoutRematches()
    {
        var state = Swiss(players: 4, round: 1, rounds: 3, topCut: 4,
            Played("Swiss", 1, 1, 1, 3), Played("Swiss", 1, 2, 2, 4));

        var next = Assert.IsType<ProgressionStep.StartRound>(_progression.DecideNext(state));

        Assert.Equal((TournamentStatusValues.Swiss, 2), (next.Status, next.RoundNumber));
        Assert.Equal(2, next.Matches.Count);
        Assert.DoesNotContain(next.Matches, match =>
            (match.Player1EntryId, match.Player2EntryId) is (1, 3L) or (3, 1L) or (2, 4L) or (4, 2L));
    }

    [Fact]
    public void RoundThatAlreadyExists_IsNotGeneratedAgain()
    {
        var state = Swiss(players: 2, round: 1, rounds: 2, topCut: 0,
            Played("Swiss", 1, 1, 1, 2), Open("Swiss", 2, 1, 1, 2));

        Assert.Equal(
            new ProgressionStep.MoveTo(TournamentStatusValues.Swiss, 2), _progression.DecideNext(state));
    }

    [Fact]
    public void LastSwissRound_SeedsTheTopCutFromStandingsAndEliminatesTheRest()
    {
        var state = Swiss(players: 12, round: 3, rounds: 3, topCut: 8, Played("Swiss", 3, 1, 1, 2));

        var cut = Assert.IsType<ProgressionStep.StartRound>(_progression.DecideNext(state));

        Assert.Equal((TournamentStatusValues.TopCut, 1), (cut.Status, cut.RoundNumber));
        Assert.Equal(
            new (long, long?)[] { (1, 8), (4, 5), (2, 7), (3, 6) },
            cut.Matches.Select(match => (match.Player1EntryId, match.Player2EntryId)));
        Assert.Equal(new long[] { 9, 10, 11, 12 }, cut.EliminatedEntryIds);
    }

    [Fact]
    public void TopCut_SkipsDroppedPlayers()
    {
        var state = Swiss(players: 5, round: 1, rounds: 1, topCut: 4, Played("Swiss", 1, 1, 1, 2));
        state = Drop(state, 2);

        var cut = Assert.IsType<ProgressionStep.StartRound>(_progression.DecideNext(state));

        Assert.Equal(
            new (long, long?)[] { (1, 5), (3, 4) },
            cut.Matches.Select(match => (match.Player1EntryId, match.Player2EntryId)));
        Assert.Empty(cut.EliminatedEntryIds);
    }

    [Fact]
    public void SwissOnlyEvent_FinishesAfterItsLastRound() =>
        Assert.IsType<ProgressionStep.Finish>(_progression.DecideNext(
            Swiss(players: 4, round: 1, rounds: 1, topCut: 0, Played("Swiss", 1, 1, 1, 2))));

    [Fact]
    public void EventWithOnePlayerLeft_Finishes() =>
        Assert.IsType<ProgressionStep.Finish>(_progression.DecideNext(
            Drop(Swiss(players: 2, round: 1, rounds: 3, topCut: 2, Bye("Swiss", 1, 1, 1)), 2)));

    [Fact]
    public void Semifinals_ProduceTheFinalAndTheThirdPlaceMatch()
    {
        var state = Knockout(players: 4, round: 1, thirdPlace: true,
            Played("TopCut", 1, 1, 1, 4), Played("TopCut", 1, 2, 2, 3));

        var final = Assert.IsType<ProgressionStep.StartRound>(_progression.DecideNext(state));

        Assert.Equal(
            new (string, long, long?)[] { ("TopCut", 1, 2), ("ThirdPlace", 4, 3) },
            final.Matches.Select(match => (match.Stage, match.Player1EntryId, match.Player2EntryId)));
    }

    [Fact]
    public void Champion_IsNotCrownedUntilTheThirdPlaceMatchIsPlayed()
    {
        RecordedMatch[] played =
            [Played("TopCut", 1, 1, 1, 4), Played("TopCut", 1, 2, 2, 3), Played("TopCut", 2, 1, 1, 2)];

        Assert.IsType<ProgressionStep.Wait>(_progression.DecideNext(
            Knockout(4, 2, true, [.. played, Open("ThirdPlace", 2, 1, 4, 3)])));
        Assert.IsType<ProgressionStep.Finish>(_progression.DecideNext(
            Knockout(4, 2, true, [.. played, Played("ThirdPlace", 2, 1, 4, 3)])));
    }

    [Fact]
    public void WinnerWhoDropped_GivesTheNextOpponentABye()
    {
        var state = Drop(Knockout(players: 4, round: 1, thirdPlace: false,
            Played("TopCut", 1, 1, 1, 4), Played("TopCut", 1, 2, 2, 3)), 1);

        var final = Assert.IsType<ProgressionStep.StartRound>(_progression.DecideNext(state));

        var match = Assert.Single(final.Matches);
        Assert.Equal((2, true), (match.Player1EntryId, match.IsBye));
    }

    [Fact]
    public void SemifinalWithOneSurvivor_IsNotMistakenForTheFinal()
    {
        // Eight-player bracket where one quarterfinal pair and later one semifinal were voided.
        var state = Knockout(players: 8, round: 2, thirdPlace: false,
            Played("TopCut", 1, 1, 1, 8), Played("TopCut", 1, 2, 4, 5),
            Played("TopCut", 1, 3, 2, 7), Played("TopCut", 1, 4, 3, 6),
            Played("TopCut", 2, 1, 1, 4), Void("TopCut", 2, 2, 2));

        var final = Assert.IsType<ProgressionStep.StartRound>(_progression.DecideNext(state));

        Assert.Equal(3, final.RoundNumber);
        Assert.True(Assert.Single(final.Matches).IsBye);
    }

    [Fact]
    public void Rewind_IsAllowedUntilALaterMatchIsReallyPlayed()
    {
        RecordedMatch[] generated =
            [Played("Swiss", 3, 1, 1, 2), Played("TopCut", 1, 1, 1, 4), Bye("TopCut", 2, 1, 1), Open("TopCut", 2, 2, 2, 3)];

        Assert.True(TournamentProgression.CanRewindKnockout(generated, roundNumber: 1));
        Assert.False(TournamentProgression.CanRewindKnockout(generated, roundNumber: 0));
        Assert.False(TournamentProgression.CanRewindKnockout([.. generated, Played("TopCut", 2, 3, 5, 6)], roundNumber: 1));
    }

    [Fact]
    public void FinishedOrUnknownStatus_Waits()
    {
        var state = Knockout(2, 1, false, Played("TopCut", 1, 1, 1, 2));

        Assert.IsType<ProgressionStep.Wait>(_progression.DecideNext(state with { Status = TournamentStatusValues.Completed }));
        Assert.IsType<ProgressionStep.Wait>(_progression.DecideNext(state with { Status = "Draft" }));
    }

    private static ProgressionState Swiss(int players, int round, int rounds, int topCut, params RecordedMatch[] matches) =>
        new(TournamentStatusValues.Swiss, rounds, round, topCut, false, Players(players), matches);

    private static ProgressionState Knockout(int players, int round, bool thirdPlace, params RecordedMatch[] matches) =>
        new(TournamentStatusValues.TopCut, 0, round, players, thirdPlace, Players(players), matches);

    /// <summary>Entry 1 is placed first, entry 2 second, and so on.</summary>
    private static List<TournamentPlayerState> Players(int count) =>
        Enumerable.Range(1, count)
            .Select(place => new TournamentPlayerState(place, place, count - place, 0, 0, 0, 0, false))
            .ToList();

    private static ProgressionState Drop(ProgressionState state, long entryId) => state with
    {
        PlayersInStandingsOrder = state.PlayersInStandingsOrder
            .Select(player => player.EntryId == entryId ? player with { IsDropped = true } : player)
            .ToList()
    };

    private static RecordedMatch Played(string stage, int round, int slot, long winner, long loser) =>
        new(stage, round, slot, winner, loser, winner, true);

    private static RecordedMatch Open(string stage, int round, int slot, long player1, long player2) =>
        new(stage, round, slot, player1, player2, null, false);

    private static RecordedMatch Bye(string stage, int round, int slot, long player) =>
        new(stage, round, slot, player, null, player, true);

    private static RecordedMatch Void(string stage, int round, int slot, long player) =>
        new(stage, round, slot, player, null, null, true);
}
