using BeybladeTournamentServer.Services;
using Xunit;

namespace BeybladeTournamentServer.Tests;

public sealed class MatchStatisticsDeltaTests
{
  [Fact]
  public void Calculate_NewResult_AddsWinnerLoserScoreAndFinishDeltas()
  {
    var currentWinner = new MatchSideResult(
        Points: 6,
        Finishes: new MatchFinishCounts(2, 0, 0));
    var currentLoser = new MatchSideResult(
        Points: 4,
        Finishes: new MatchFinishCounts(1, 0, 1));

    var delta = MatchStatisticsDeltaCalculator.Calculate(
        current: currentWinner,
        currentOpponent: currentLoser,
        previous: default,
        previousOpponent: default,
        wasCompleted: false,
        isWinner: true,
        wasWinner: false,
        wasLoser: false,
        eliminate: false);

    Assert.Equal(1, delta.Wins);
    Assert.Equal(0, delta.Losses);
    Assert.Equal(6, delta.PointsGiven);
    Assert.Equal(4, delta.PointsReceived);
    Assert.Equal(new MatchFinishCounts(2, 0, 0), delta.Finishes);
    Assert.Equal(new MatchFinishCounts(1, 0, 1), delta.FinishesLost);
    Assert.False(delta.Eliminate);
  }

  [Fact]
  public void Calculate_CorrectedResult_ReversesPreviousOutcomeAndAppliesNewOutcome()
  {
    // The previous result was a P1 win (5-2). The corrected result is a P2 win (4-6).
    var currentP1 = new MatchSideResult(4, new MatchFinishCounts(1, 0, 1));
    var currentP2 = new MatchSideResult(6, new MatchFinishCounts(2, 0, 0));
    var previousP1 = new MatchSideResult(5, new MatchFinishCounts(1, 1, 0));
    var previousP2 = new MatchSideResult(2, new MatchFinishCounts(0, 1, 0));

    var p1Delta = MatchStatisticsDeltaCalculator.Calculate(
        current: currentP1,
        currentOpponent: currentP2,
        previous: previousP1,
        previousOpponent: previousP2,
        wasCompleted: true,
        isWinner: false,
        wasWinner: true,
        wasLoser: false,
        eliminate: true);
    var p2Delta = MatchStatisticsDeltaCalculator.Calculate(
        current: currentP2,
        currentOpponent: currentP1,
        previous: previousP2,
        previousOpponent: previousP1,
        wasCompleted: true,
        isWinner: true,
        wasWinner: false,
        wasLoser: true,
        eliminate: false);

    Assert.Equal(-1, p1Delta.Wins);
    Assert.Equal(1, p1Delta.Losses);
    Assert.Equal(-1, p1Delta.PointsGiven);
    Assert.Equal(4, p1Delta.PointsReceived);
    Assert.Equal(new MatchFinishCounts(0, -1, 1), p1Delta.Finishes);
    Assert.Equal(new MatchFinishCounts(2, -1, 0), p1Delta.FinishesLost);
    Assert.True(p1Delta.Eliminate);

    Assert.Equal(1, p2Delta.Wins);
    Assert.Equal(-1, p2Delta.Losses);
    Assert.Equal(4, p2Delta.PointsGiven);
    Assert.Equal(-1, p2Delta.PointsReceived);
    Assert.Equal(new MatchFinishCounts(2, -1, 0), p2Delta.Finishes);
    Assert.Equal(new MatchFinishCounts(0, -1, 1), p2Delta.FinishesLost);
    Assert.False(p2Delta.Eliminate);
  }

  [Fact]
  public void Calculate_CompletedMatchWithNoRecognizedPreviousWinner_DoesNotInventPriorWinOrLoss()
  {
    var current = new MatchSideResult(3, new MatchFinishCounts(1, 0, 0));
    var opponent = new MatchSideResult(1, new MatchFinishCounts(0, 0, 1));

    var delta = MatchStatisticsDeltaCalculator.Calculate(
        current,
        opponent,
        previous: new MatchSideResult(2, new MatchFinishCounts(0, 1, 0)),
        previousOpponent: new MatchSideResult(2, new MatchFinishCounts(0, 1, 0)),
        wasCompleted: true,
        isWinner: true,
        wasWinner: false,
        wasLoser: false,
        eliminate: false);

    Assert.Equal(1, delta.Wins);
    Assert.Equal(0, delta.Losses);
    Assert.Equal(1, delta.PointsGiven);
    Assert.Equal(-1, delta.PointsReceived);
  }
}
