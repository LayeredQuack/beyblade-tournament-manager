# Phase 2 — Server Round Progression Refactor

This pass is based on the Phase 1 refactored archive. It is limited to server round progression and match-statistics consolidation.

## Changes in this pass

- `RoundProgressionService.IsRoundCompleteAsync` now owns the shared "round has matches / all matches complete" decision used by Swiss and Top-Cut progression. The caller-specific error text is preserved.
- Third-place readiness now consumes the existing `RoundReadiness` value instead of unpacking a separate `(count, incomplete)` tuple.
- `MatchStatisticsDeltaCalculator` computes each player's deltas once, including wins, losses, points, own finishes, opponent finishes lost, and knockout elimination intent.
- `MatchResultService` passes the same immutable delta to both tournament-entry and lifetime-stat persistence, avoiding separate mirrored arithmetic paths.
- `AddStatisticsDeltaParameters` shares the common SQL parameter binding while each table keeps its own SQL statement and transaction.
- Tests cover new results, correction of a previously completed winner, a completed record whose prior winner cannot be resolved, and promotion of the active side when a dropped player occupied player 1.

## Existing Phase 1 consolidations retained

- `TournamentStandingsOrder.Sql` remains the shared SQL ordering used by tournament snapshots and Top-Cut seed loading.
- `AutomaticByeHandler.CollapseDroppedSides` remains the common pure dropped-side rule used by future bracket generation and the player-drop workflow.
- `SetTournamentStageAsync` remains the shared status/current-round transition helper for entry into Top-Cut.
- Match and progression updates remain inside the existing transaction boundaries.

## Deliberately not changed

- Swiss pairing and single-elimination bracket engines remain separate.
- Entry statistics and lifetime statistics retain separate SQL updates because their schemas differ; only the common delta calculation and shared parameters were consolidated.
- This does not implement rollback of a previously persisted knockout result after later bracket rounds have already been generated. That requires an explicit server-side correction/rollback policy, not just reversing counters.
- `RoundProgressionService` remains the transaction orchestrator. A larger service decomposition should follow integration tests for the full transaction workflows.

## Verification

Run from `server/`:

```bash
dotnet test BeybladeTournamentServer.sln
```

The source-editing environment used for this pass did not have the .NET SDK installed, so the .NET build and tests were not executed here.
