namespace BeybladeTournamentServer.TournamentLogic;

/// <summary>
/// Pure rules for automatic byes. Persistence (wins / byes / completed match rows)
/// lives in <c>MatchWriter</c>.
///
/// A bye is awarded automatically when:
/// <list type="bullet">
///   <item>Swiss pairing: the active field is odd.</item>
///   <item>Knockout opening: empty power-of-two slots sit opposite a high seed.</item>
///   <item>Knockout later rounds: one side of a planned pairing has dropped.</item>
///   <item>Drop: an unfinished match loses one player; the remaining opponent receives a bye.</item>
/// </list>
/// Byes are always completed immediately — they never wait for a recorded score.
/// </summary>
public static class AutomaticByeHandler
{
  public static PlannedMatch SwissBye(int roundNumber, long recipientEntryId)
  {
    return new PlannedMatch(
        Stage: "Swiss",
        RoundNumber: roundNumber,
        BracketSlot: 0,
        Player1EntryId: recipientEntryId,
        Player2EntryId: null,
        IsBye: true);
  }

  /// <summary>
  /// After pairing, convert any match with a missing or dropped side into a
  /// completed-bye shape for the remaining player. Matches where both sides
  /// are gone are omitted.
  ///
  /// Bracket slots are preserved so knockout structure stays intact.
  /// </summary>
  public static IReadOnlyList<PlannedMatch> CollapseDroppedSides(
      IReadOnlyList<PlannedMatch> plannedMatches,
      IReadOnlySet<long> droppedEntryIds)
  {
    ArgumentNullException.ThrowIfNull(plannedMatches);
    ArgumentNullException.ThrowIfNull(droppedEntryIds);

    var result = new List<PlannedMatch>(plannedMatches.Count);

    foreach (var match in plannedMatches)
    {
      var p1Dropped = droppedEntryIds.Contains(match.Player1EntryId);
      var p2Missing = match.Player2EntryId is null;
      var p2Dropped = match.Player2EntryId is long player2Id
          && droppedEntryIds.Contains(player2Id);

      if (p1Dropped && (p2Missing || p2Dropped))
      {
        continue;
      }

      if (match.IsBye || p2Missing || p2Dropped)
      {
        result.Add(match with
        {
          Player1EntryId = p1Dropped
              ? match.Player2EntryId!.Value
              : match.Player1EntryId,
          Player2EntryId = null,
          IsBye = true
        });
        continue;
      }

      if (p1Dropped)
      {
        result.Add(match with
        {
          Player1EntryId = match.Player2EntryId!.Value,
          Player2EntryId = null,
          IsBye = true
        });
        continue;
      }

      result.Add(match);
    }

    return result;
  }
}
