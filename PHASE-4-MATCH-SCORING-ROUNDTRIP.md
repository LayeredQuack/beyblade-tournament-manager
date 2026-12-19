# Phase 4 — Match scoring round-trip integrity

## Scope

This phase closes a data-contract gap between persisted match scoring and the client editor. It does not change scoring rules, standings order, tournament progression, or database schema.

## Problem

The database already persisted six finish counters for each match (three-, two-, and one-point finishes for each player), and `MatchResultService` used those stored values when calculating the delta for an edited result. However, `TournamentMatch` snapshots exposed only total player scores.

As a result, `SwissRowComponent` could not restore the existing finish counters when an operator reopened a completed match. Its edit draft initialized all six counters to zero. Saving an otherwise unchanged result therefore sent zero finish counters to the server and could erase the match's finish breakdown and reverse the corresponding standings statistics.

## Changes

- Extended the server `TournamentMatch` socket contract with all six persisted finish counters.
- Extended `TournamentQueryService` to select those counters from `matches`, defaulting null database values to zero, and include them in each snapshot match.
- Regenerated `client/src/generated/socket-message/index.ts` from the C# socket contracts. The generated file was not edited manually.
- Updated `SwissRowComponent.resetDraftFromMatch` to initialize its edit draft from the persisted match counters.
- Updated Top-Cut test fixtures for the expanded generated match contract.
- Added Swiss row regression tests proving that an edit restores and re-submits the existing finish counters unchanged.

## Verification

- Socket TypeScript contracts were regenerated successfully using `scripts/generate-socket-ts.mjs`.
- TypeScript syntax checks and focused strict compilation are recorded with the patch verification.
- Full Angular build and Vitest execution could not be completed in this environment because `npm ci` timed out.
- .NET build/tests could not be run because the .NET SDK is unavailable in this environment.

Run in the project environment:

```bash
cd client
npm ci
npm run build
npm test

cd ../server
dotnet test BeybladeTournamentServer.sln
```

## Compatibility

The six new response fields are additive. The database schema and incoming `record-match-result` request are unchanged. The server remains the source of truth for persisted results and standings.
