namespace BeybladeTournamentServer.Services;

/// <summary>
/// Finish counts recorded for one side of a match.
/// </summary>
internal readonly record struct MatchFinishCounts(int Three, int Two, int One)
{
  public static MatchFinishCounts operator -(MatchFinishCounts current, MatchFinishCounts previous) =>
      new(
          current.Three - previous.Three,
          current.Two - previous.Two,
          current.One - previous.One);
}

/// <summary>
/// A single player's score and finish counts for one match result.
/// </summary>
internal readonly record struct MatchSideResult(int Points, MatchFinishCounts Finishes);

/// <summary>
/// Statistic changes caused by replacing a match's previous result with its current result.
/// Finish counts lost are the opponent's finish-count changes, as stored by lifetime stats.
/// </summary>
internal readonly record struct MatchStatisticsDelta(
    int Wins,
    int Losses,
    int PointsGiven,
    int PointsReceived,
    MatchFinishCounts Finishes,
    MatchFinishCounts FinishesLost,
    bool Eliminate);

/// <summary>
/// Pure calculation of per-player stat deltas. Keeping the calculation independent of SQL
/// makes result corrections symmetric and straightforward to regression-test.
/// </summary>
internal static class MatchStatisticsDeltaCalculator
{
  public static MatchStatisticsDelta Calculate(
      MatchSideResult current,
      MatchSideResult currentOpponent,
      MatchSideResult previous,
      MatchSideResult previousOpponent,
      bool wasCompleted,
      bool isWinner,
      bool wasWinner,
      bool wasLoser,
      bool eliminate)
  {
    var previousOwn = wasCompleted ? previous : default;
    var previousOpponentResult = wasCompleted ? previousOpponent : default;

    return new MatchStatisticsDelta(
        Wins: (isWinner ? 1 : 0) - (wasCompleted && wasWinner ? 1 : 0),
        Losses: (!isWinner ? 1 : 0) - (wasCompleted && wasLoser ? 1 : 0),
        PointsGiven: current.Points - previousOwn.Points,
        PointsReceived: currentOpponent.Points - previousOpponentResult.Points,
        Finishes: current.Finishes - previousOwn.Finishes,
        FinishesLost: currentOpponent.Finishes - previousOpponentResult.Finishes,
        Eliminate: eliminate);
  }
}
