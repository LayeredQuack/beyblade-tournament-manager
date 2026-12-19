# Phase 3 — Client/server ownership and Top-Cut restoration

## Scope

This phase makes the server snapshot authoritative for Top-Cut progression and protects the selected tournament view from stale WebSocket snapshots. It does not change server progression algorithms or database behavior.

## Changes

### Top-Cut snapshot reconstruction

- The bracket is rebuilt from the latest server `TournamentMatch[]` snapshot.
- Persisted opening-round bracket slots are used to restore the original bracket shape, including when a dropped player has caused a match to become a bye.
- Completed match results are replayed only to construct the client-side display projection: winner/loser indicators, downstream slots, third-place participants, and champion.
- Backend match IDs and the exact persisted `player1`/`player2` entry-ID order are retained on every hydrated bracket match.

### Server-authoritative result submission

- `TopCutComponent.confirm()` and `pickWinner()` no longer apply results to local bracket state or advance downstream matches optimistically.
- They submit a result using the persisted backend match ID and wait for the server's `tournament-state` snapshot to rebuild the bracket.
- Visible slot scores are translated into the backend's persisted player order before sending. This matters in later rounds where the visual bracket slot order can differ from the database match's player order.
- Pending submissions disable score and winner controls. Server errors release the pending state and are shown against the affected match.
- Champion notifications are emitted only after a new authoritative snapshot changes the hydrated champion.

### Tournament snapshot synchronization

- A snapshot always refreshes the active-tournament list.
- Only a snapshot for the currently selected tournament can replace `currentTournament`.
- Selecting or creating another tournament clears the previous detail snapshot while the new one loads.
- Delayed responses or broadcasts for another tournament can no longer switch the selected tournament or replace the visible bracket.

## Regression coverage added

- Reconstructs the future-round bracket from completed server matches.
- Maps scores correctly when the backend's player order is reversed relative to visible bracket slots.
- Rejects a score mapping if the bracket participants no longer match the persisted match.
- Ignores stale snapshots for a non-selected tournament.
- Applies snapshots for the selected tournament.
- Clears the previous tournament detail when selection changes.

## Verification

- The pure bracket utility passed a strict TypeScript compile using the available global TypeScript compiler.
- A Node smoke test passed for completed-round hydration and reversed backend score ordering.
- Modified TypeScript files passed TypeScript parser syntax checks.
- Full Angular build and Vitest suite were not run: dependency installation (`npm ci`) timed out in the execution environment. Run `npm ci`, `npm run build`, and `npm test` in the project environment before merging.

## Deliberate non-goals

- No server-side progression logic or database schema was changed.
- No client-side rollback/undo of completed knockout results was introduced.
- `bracket.util.ts` still replays authoritative completed matches to produce the bracket display. It is a projection of server state, not an independent authority for deciding match outcomes or creating persisted rounds.
