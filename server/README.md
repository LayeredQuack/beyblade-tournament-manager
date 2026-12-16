# Beyblade Tournament Server (.NET C#)

ASP.NET Core backend responsible for authoritative tournament state, WebSocket broadcasts, SQLite persistence, and hosting the compiled Angular 21 client.

## Responsibilities
- **WebSocket / Hub Layer:** Maintain real-time connections with connected clients and broadcast match updates, standings changes, and round transitions via `/ws` endpoint using `SocketEnvelope<TPayload>` with `JsonNamingPolicy.CamelCase`.
- **Persistence (SQLite):** Read and write tournaments, players, matches, and standings so active and historical tournaments are preserved.
- **Tournament Rules & Validation:** Validate inputs and scores, compute player records (`wins`, `losses`, `points_given`, `points_received`), generate Swiss pairings, handle byes, and seed the single-elimination top cut.
- **Client Hosting:** Serve static Angular build assets and SPA fallback routing from the server.

## Planned Data Entities (SQLite)
- `tournaments` — name, status (`Swiss`, `TopCut`, `Completed`), `swiss_rounds_total`, `current_round`, `top_cut_size` (default `8`), timestamps.
- `tournament_entries` — per-tournament player `username`, `seed`, `wins`, `losses`, `byes`, `points_given`, `points_received`, `is_eliminated`.
- `matches` — `tournament_id`, `stage` (`Swiss`, `TopCut`, `ThirdPlace`), `round_number`, `bracket_slot`, `player1_entry_id`, `player2_entry_id` (nullable for bye), `winner_entry_id`, `player1_points`, `player2_points`, `is_completed`, `completed_at`.

## Checklist
- [X] Fix template build errors (`Program.cs` missing `Endpoints` namespace, `CampaignSocketService.cs` missing `Models` / `Match` and `volatile` type rules).
- [X] Confirm working socket connection between server and client.
- [ ] Configure SQLite connection and read/write test.
- [ ] Serve Angular 21 build output from ASP.NET Core.
- [ ] Implement tournament creation, match result recording, Swiss pairing, standings calculation, and single-elimination bracket progression.
- [ ] Expose endpoints/queries for active tournament progress and past tournaments.

## Swiss Progression
Tournament status = `Swiss`

If current Swiss round is not the final Swiss round:
    Generate next Swiss pairings.
    Increment `current_round`.

If current Swiss round is final and `top_cut_size` = 0:
    Mark tournament `Completed`.

If current Swiss round is final and `top_cut_size` > 0:
    Load final standings.
    Select the top `top_cut_size` players.
    Seed them by final standing rank.
    Create opening TopCut bracket matches.
    Set tournament status = `TopCut`.
    Set `current_round` = 1.

## Direct-Elimination Progression
Tournament status = `TopCut`
`current_round` = 1

Create opening bracket at tournament creation.
Persist byes as completed matches.
Once all matches in the round are complete:
    Generate the next TopCut round from winners.

When two semifinal matches are complete:
    Generate the final.
    If `includeThirdPlaceMatch` = true:
        Generate the ThirdPlace match from semifinal losers.

When final is complete:
    If no third-place playoff exists, mark tournament `Completed`.
    If a third-place playoff exists, wait until it is also complete.

## WebSocket Contracts & Step 5 Roadmap

### Supported Message Types
The server uses `SocketMessageTypes` and `SocketContractValues` to define message contracts:
- `TournamentStatusValues` — status constants (`Swiss`, `TopCut`, `Completed`)
- `MatchStageValues` — stage constants (`Swiss`, `Quarterfinal`, `Semifinal`, `Final`, `ThirdPlace`, `TopCut`)
- `NextMatchStatusValues` — next match status constants (`match-available`, `round-complete`, `next-round-required`, `top-cut-required`, `tournament-completed`)
- `TournamentChangeTypeValues` — change type constants (`tournament-created`, `match-result-recorded`, `round-generated`, `top-cut-started`, `tournament-completed`)

### Payload Types
Generated TypeScript contracts are created from C# using `scripts/generate-socket-ts.mjs`:
- `PlayerProfile` — player profile data (id, username, displayName, profilePictureUrl, createdAt)
- `PlayerRecord` — tournament record (tournamentsPlayed, tournamentsWon, matchWins, matchLosses, byes, pointsGiven, pointsReceived)
- `PlayerListItem` — combined player and record
- `StartTournamentRequestPayload` — tournament creation payload (name, swissRoundsTotal, topCutSize, players)
- `RecordMatchResultRequestPayload` — match result recording (tournamentId, matchId, player1Points, player2Points, winnerEntryId)
- `TournamentSummary` — tournament summary (id, name, status, swissRoundsTotal, currentRound, topCutSize, playerCount, createdAt, completedAt)
- `TournamentPlayer` — tournament player entry (entryId, playerId, username, displayName, profilePictureUrl, seed, isEliminated)
- `TournamentStanding` — player standings (rank, player, wins, losses, byes, pointsGiven, pointsReceived, pointDifferential)
- `TournamentMatch` — match data (id, tournamentId, stage, roundNumber, bracketSlot, player1, player2, winnerEntryId, player1Points, player2Points)
- `TournamentSnapshot` — complete tournament snapshot (tournament, players, standings, matches)

### Step 5 Implementation Notes
- `record-match-result` (`RecordMatchResultRequestPayload`) is part of the contract/client flow but still needs backend handling in Step 5 alongside contract cleanup/verification.
- TypeScript contracts are auto-generated from C# socket message definitions using the `generate-socket-ts.mjs` script.

## Database Structure & Persistence

### SQLite Setup
The server uses SQLite for persistence (configured in `DatabaseInitializer.cs`). The initializer ensures required columns exist, including the `include_third_place_match` column on tournaments table.

### Main Tables/Entities
- **Tournaments** — stores tournament metadata and state
- **Tournament Entries** — stores player entries per tournament with stats
- **Matches** — stores match results and progression data

### Storage & Query Patterns
- Tournament snapshots (summary, players, standings, matches) are stored and queried for client broadcasts
- Matches are persisted with stage (`Swiss`, `TopCut`, `ThirdPlace`) to track progression through Swiss rounds then top cut bracket
- Standings are calculated from player records (wins, losses, points given/received, point differential)

## Current Code Structure

### Key Folders and Files in `server/`

#### Root Level
- `Program.cs` — ASP.NET Core entry point, WebSocket hub configuration, static file serving for Angular build
- `appsettings.json` — configuration (connection strings, settings)

#### Data
- `DatabaseInitializer.cs` — SQLite connection setup, ensures required columns exist (including `include_third_place_match`)

#### Services
- `TournamentStoreService` — manages tournament state persistence and queries
- `TournamentLogic/` — contains tournament engines:
  - `OpponentPair.cs` — opponent pairing logic for Swiss rounds
  - `SingleEliminationBracketEngine.cs` — single elimination bracket generation (creates next round, third place match)
  - `TournamentFormatPlanner.cs` — creates tournament formats (Swiss and Single Elimination)

#### SocketMessage
- `SocketContractValues.cs` — constant values for status/stage enums
- `SocketMessageTypes.cs` — message type definitions
- `scripts/generate-socket-ts.mjs` — TypeScript contract generation script that parses C# socket message files and generates TypeScript interfaces
