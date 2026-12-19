# Round Progression Refactor

This patch applies the first implementation pass from the Round Progression Quality & Reuse Audit.

## Client changes

- Top-Cut state is rebuilt from the server's persisted match rows. Opening-round slots are reconstructed from `bracketSlot`, then completed results are replayed in round order.
- Persisted backend match IDs are stored on each client bracket match and used directly when saving results. Player-pair guessing was removed.
- Top-Cut scoring is blocked until the server has created the match row. This prevents a user from entering a result into a locally predicted future round that has no backend match ID yet.
- Top-Cut players are projected from bracket-stage matches rather than Swiss matches, so non-qualifiers are excluded while dropped players remain available to render historical matches. Persisted bracket slots preserve the original layout after a drop.
- The requested Top-Cut size determines the bracket size even if players subsequently drop; the client no longer shrinks and renumbers the bracket.
- Local-only Top-Cut undo was removed. The server does not expose a persisted undo/rollback operation, so presenting an undo control would leave server state unchanged and mislead the operator.
- Standings sorting is consolidated in `standings.util.ts`.
- Finish point addition is consolidated in `scoring.util.ts` and reused by Swiss and Top-Cut.
- Both tournament snapshot WebSocket message types now use the same snapshot-application path. Completed tournaments are removed from the active-tournament list.

## Server changes

- Swiss and Top-Cut progression use one round-readiness helper while preserving their distinct progression rules.
- The repeated Swiss-to-Top-Cut status/current-round update uses one transaction-aware helper.
- The in-progress drop workflow now delegates its pure dropped-side/bye/void decision to the existing `AutomaticByeHandler`, while `MatchWriter` remains responsible for persistence.
- Top-Cut seeding uses the same tie-break order as displayed server standings through `TournamentStandingsOrder`.
- Mirrored tournament-entry and lifetime-statistics SQL updates in `MatchResultService` are parameterized helper methods. Transaction ownership and progression invocation remain in `RecordMatchResultAsync`.
- Added `BeybladeTournamentServer.Tests` with unit coverage for Swiss bye selection, rematch fallback, bracket seed/bye generation, third-place pairing, and dropped-side bye handling.

## Files changed

### Updated

- `README.md`
- `client/src/components/pages/bracket/bracket.component.ts`
- `client/src/components/pages/bracket/swiss/swiss-row.component/swiss-row.component.ts`
- `client/src/components/pages/bracket/top-cut.component/bracket.util.ts`
- `client/src/components/pages/bracket/top-cut.component/player.adapter.ts`
- `client/src/components/pages/bracket/top-cut.component/top-cut.component.html`
- `client/src/components/pages/bracket/top-cut.component/top-cut.component.ts`
- `client/src/services/tournament-service.ts`
- `server/BeybladeTournamentServer/Services/MatchResultService.cs`
- `server/BeybladeTournamentServer/Services/RoundProgressionService.cs`
- `server/BeybladeTournamentServer/Services/TournamentEditService.cs`
- `server/BeybladeTournamentServer/Services/TournamentQueryService.cs`
- `server/BeybladeTournamentServer.sln`

### New

- `client/src/components/pages/bracket/scoring.util.ts`
- `client/src/components/pages/bracket/scoring.util.spec.ts`
- `client/src/components/pages/bracket/standings.util.ts`
- `client/src/components/pages/bracket/standings.util.spec.ts`
- `client/src/components/pages/bracket/top-cut.component/bracket.util.spec.ts`
- `server/BeybladeTournamentServer/Services/TournamentStandingsOrder.cs`
- `server/BeybladeTournamentServer.Tests/BeybladeTournamentServer.Tests.csproj`
- `server/BeybladeTournamentServer.Tests/TournamentLogicTests.cs`

## Verification

- The pure TypeScript utility files type-check with the globally available TypeScript compiler.
- Full Angular tests/build were not run: dependencies were not present, and `npm ci` did not finish within the available execution window.
- .NET tests/build were not run: the .NET SDK is not installed in the execution environment.
- Run `npm test` and `npm run build` from `client/`.
- Run `dotnet test BeybladeTournamentServer.sln` from `server/`.

## Important follow-up

The Top-Cut undo control remains intentionally unavailable until a server-side rollback operation is designed. A correct rollback must reverse match statistics, lifetime statistics, eliminations, downstream bracket progression, third-place state, and tournament completion atomically. A client-only reset is not sufficient.
