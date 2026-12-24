# Server (ASP.NET Core / .NET 10)

`BeybladeTournamentServer` is the system of record. It accepts JSON WebSocket messages on **`/ws`**, applies Swiss pairing and single-elimination rules, writes SQLite, and serves the compiled Angular SPA from `www/browser`.

HTTP serves static files and the SPA, plus the REST integration routes `/CreateTournament`, `/api/tournaments/{id}`, and the outbound notification client. Tournament commands in the UI still use `/ws`. CORS is wide open (`AllowAnyOrigin`) so `ng serve` on :4200 can reach the server during development; in the hosted layout the SPA and socket share origin.

Target framework `net10.0`. Runtime packages that matter: `Microsoft.Data.Sqlite`.

After each `dotnet build`, Node runs `scripts/generate-socket-ts.mjs` and rewrites `client/src/generated/socket-message/index.ts` from the C# contracts. Skip with `-p:SkipTypeGen=true`.

---

## Host (`Program.cs`)

Composition root:

- Registers every service below as a **singleton**.
- Runs `DatabaseInitializer.InitializeAsync` before accepting traffic.
- Enables CORS and WebSockets.
- Maps `POST /CreateTournament` for REST-created single-elimination events and `GET /api/tournaments/{id}` for read-back.
- Runs a SQLite-backed REST outbox which posts completed Top Cut rewards to `/roundWinners` and upcoming matchups to `/api/tournament/matchups` at the configured REST TARGET.
- Maps `/ws` (see **Realtime** below).
- Serves `Angular:BuildPath` (`../www/browser` relative to CWD) with default files, static files, and `MapFallbackToFile("index.html")`. Missing folder → warning + empty directory.
- Binds `http://0.0.0.0:{Port}` from `appsettings.json` (default **5001**).

## Operator access (`Access/`)

- `OperatorAccess` keeps the salted PIN hash and the hashes of login tokens in `<database>.operator.json`, next to the database and not in it, so restoring a backup never changes the PIN. Delete the file to start without a PIN.
- `ClientSession` is one connected browser. `HostComputer` decides whether it runs on the server's own computer, which is the only place where the first PIN can be set.
- Messages are for operators unless a module lists them in `PublicMessages`. A new message is therefore closed until someone opens it.
- `RequireOperator()` protects HTTP routes with the `X-Operator-Token` header (photo upload and backup download). The REST integration routes are open.

## Realtime (`Realtime/`)

- `SocketEndpoint` accepts connections and reads text frames. Binary frames are logged and ignored.
- `SocketMessageRouter` parses the envelope, finds the handler for its `type`, runs changes one at a time, turns exceptions into `error` replies, and sends the broadcast and then the reply.
- `TournamentMessages`, `PlayerMessages` and `RestTargetMessages` hold one small handler per message. To add a message, add its type and payload in `SocketMessage/` and one handler here.
- `TournamentBroadcaster` is the only place that sends to other clients. They get `tournament-changed` with no request ID; the sender gets only the reply, carrying its own `requestId`.

| Incoming `type` | Service method | Outgoing `type` |
| --- | --- | --- |
| `get-active-tournaments` | `GetActiveTournamentsAsync` | `active-tournaments-loaded` |
| `get-tournament` | `GetTournamentAsync` | `tournament-state` |
| `get-past-tournaments` | `GetPastTournamentsAsync` | `past-tournaments-loaded` |
| `get-next-match` | `GetNextMatchAsync` | `next-match-loaded` |
| `start-tournament` | `CreateTournamentAsync` | `tournament-created` (`CreatedTournamentResult`) |
| `update-tournament` | `UpdateTournamentAsync` | `tournament-state` |
| `drop-tournament-player` | `DropTournamentPlayerAsync` | `tournament-state` |
| `swap-tournament-player` | `SwapTournamentPlayerAsync` | `tournament-state` |
| `record-match-result` | `RecordMatchResultAsync` | `tournament-state` |
| `update-match-beyblades` | `UpdateMatchBeybladesAsync` | `tournament-state` |
| `generate-next-round` | `GenerateNextRoundAsync` | `tournament-state` |
| `get-players` | `PlayerDirectoryService.GetPlayersAsync` | `players-loaded` |
| `update-player` | `PlayerDirectoryService.UpdatePlayerAsync` | `player-updated` |
| `create-player` | `PlayerDirectoryService.CreatePlayerAsync` | `player-created` |
| `get-blader-profile` | `BladerProfileService` | `blader-profile-loaded` |
| `set-operator-pin`, `operator-login`, `operator-resume`, `operator-logout` | `OperatorAccess` | `operator-logged-in`, `access-state` |
| `get-tournament-changes`, `undo-tournament-change` | `ChangeLogService` | `tournament-changes-loaded`, `tournament-state` |
| `get-backups`, `create-backup`, `restore-backup` | `BackupService` | `backups-loaded`, `data-restored` |

Exceptions map to `VALIDATION_ERROR` / `INVALID_STATE` / `NOT_FOUND` / `INVALID_JSON` / `INTERNAL_ERROR`. Tournament mutation handlers broadcast `tournament-changed` snapshots to all other connected clients.

---

## Services

The message handlers call these services directly. They share `TournamentDbAccess`; rules that need no database live in `Services/TournamentLogic/`.

```
TournamentMessages  →  TournamentQueryService, TournamentLifecycleService, MatchResultService,
                       MatchBeybladesService, RoundProgressionService, TournamentEditService
PlayerMessages      →  PlayerDirectoryService

shared: TournamentDbAccess, MatchWriter, PlayerStatistics, ProgressionStore
rules:  TournamentFormatPlanner, SwissPairingEngine, SingleEliminationBracketEngine, TournamentProgression
```

### `PlayerDirectoryService`

Registered as its own singleton. Shares `TournamentDbAccess`.

- **`GetPlayersAsync`** — optional `searchText` (username or display name, `LIKE` / case-insensitive), `limit` (default 500, max 2000), `offset`. When `includeRecords` is true (the client always sends true), each `PlayerListItem` includes:
  - `tournamentsPlayed` — distinct `tournament_entries`
  - `tournamentsWon` — titles, decided by `TournamentChampion`, the same rule that names the champion on screen
  - match W/L, byes, points for/against from `player_lifetime_stats`
- **`UpdatePlayerAsync`** — required display name (same 1–32 / charset rules as tournament setup). `contactInfo` is optional multiline text (max 500 characters); `profilePictureUrl` may be null to clear. Username is not editable. Missing id → `NOT_FOUND`.
- **`CreatePlayerAsync`** — insert username (lowercase) + display name. `contactInfo` and `profilePictureUrl` are optional (`null` stores no contact details or photo). Duplicate username → `INVALID_STATE`. Also ensures a `player_lifetime_stats` row. Contact info and a photo can be added or changed later with `UpdatePlayerAsync`.

### `ChangeLogService` and `TournamentChangeRecorder`

Before every change the event is copied, and once the change is saved the copy goes into the change log. If writing the log or a backup fails, the change still stands and the error is only logged. Undo puts the copy back and recalculates the statistics, so it also removes a round that the change had started. Only the newest change can be undone.

### `BackupService`

Copies the database at the start of each round and when an event ends, keeps the newest 60, and checks a backup before restoring it. The current data is backed up first.

### `StadiumAssigner`

Gives free stadiums to waiting matches after every change, in the order of `TournamentLogic/MatchQueue`. A match keeps its stadium until it is finished.

### `TournamentDbAccess`

Opens `SqliteConnection` from `ConnectionStrings:TournamentDb` and turns on `PRAGMA foreign_keys = ON`. `BeginTransactionAsync` starts a `ReadCommitted` transaction on an existing connection. Every mutating service opens one connection, one transaction, commits on success, rolls back on throw.

### `TournamentQueryService`

Read model for the UI.

- **`GetActiveTournamentsAsync`** — ids of tournaments whose status is not `Completed` (newest first), then loads a full snapshot for each.
- **`GetTournamentAsync`** — one `TournamentSnapshot`:
  - summary (id, name, status, Swiss/top-cut settings, player count)
  - players + standings from `tournament_entries JOIN players`, ranked as: active first, then wins, 3/2/1-point finishes, point differential, points given, seed
  - every match in the event, with player1 required and player2/winner nullable

Missing tournament → `KeyNotFoundException` (socket `NOT_FOUND`). This is also how `MatchResultService` and `RoundProgressionService` return the post-mutation snapshot.

### `TournamentLifecycleService`

Creates an event from `StartTournamentRequestPayload`.

**Validation / identity**

- Tournament name required (trimmed).
- At least two *distinct* players after username normalization.
- Username: trim, lowercase, 1–32 chars, `^[a-z0-9_.-]+$`.
- Display name: trim, 1–32 chars, `^[A-Za-z0-9 _.-]+$`; empty display name falls back to the username.
- If `TopCutSize > player count`, the request is rewritten to direct elimination (`SwissRoundsTotal = 0`, `TopCutSize = playerCount`) before the planner runs.

**Persistence (one transaction)**

1. Find or insert each `players` row; update `display_name` when the username already exists.
2. `INSERT OR IGNORE` a `player_lifetime_stats` row per player.
3. Insert `tournaments` (`Swiss` or `TopCut` depending on start mode, round `1`, planner’s Swiss/top-cut/third-place flags).
4. Insert `tournament_entries` with seed = registration order (1-based).
5. Ask the engines for the opening round (`SwissPairingEngine.CreateRoundOne` or `SingleEliminationBracketEngine.CreateOpeningRound`).
6. Insert those `matches`. Bye rows are stored already completed: winner = player1, `player2_entry_id` NULL, and the recipient’s entry + lifetime stats get `wins + 1`, `byes + 1`.

Returns `CreatedTournamentResult` (id, name, Swiss rounds, top-cut size, player count). Does not emit a snapshot; the client typically follows with `get-tournament`.

### `MatchResultService`

Records or **corrects** a completed match (`RecordMatchResultRequestPayload`).

**Rejected**

- Non-positive tournament/match ids
- Negative points or finish counts
- Tied point totals
- Finish-count totals that are non-zero but do not equal that player’s points
- Scoring a bye (`player2_entry_id` is NULL)
- Match not in that tournament

**Write path**

1. Load the existing match (including previous winner/points/finishes if it was already completed).
2. Winner = side with more points.
3. Update the match row (points, six finish columns, winner, `is_completed`, `completed_at`).
4. Correcting a knockout winner after the next round was drawn rewinds that round, if none of it has been played.
5. In a top-cut match, both players' elimination is worked out again: out if they dropped or lost any completed top-cut match.
6. `PlayerStatistics` recalculates standings and career totals.
7. Commit, then return a fresh snapshot from `TournamentQueryService`.

After the score is written, this service calls `RoundProgressionService.TryAdvanceIfRoundCompleteAsync` **on the same transaction**. If that was the last unfinished match of the round, the snapshot returned to the client already includes the next Swiss round, a seeded top-cut bracket, or `status = Completed`.

### `PlayerStatistics`

Rebuilds wins, losses, byes, points and finishes from the match records, for the event's entries and for the career totals of everyone in it. Nothing is added or subtracted along the way, so the numbers cannot drift.

A finished match counts for whoever actually played it: when a player is swapped out, `matches.player1_played_by` / `player2_played_by` keep their finished matches on their own career record.

### `MatchBeybladesService`

Persists match-specific combo notes for one participant at a time.

- `UpdateMatchBeybladesAsync` requires positive tournament, match, and entry IDs.
- The selected `entryId` must be either `player1_entry_id` or `player2_entry_id` on that match.
- The trimmed text is limited to 2,000 characters. An empty string clears the value.
- `player1_beyblades` and `player2_beyblades` are separate columns so each participant can have their own combo in every Swiss, TopCut, or ThirdPlace match.
- Commits the change and returns a fresh tournament snapshot.

### `RoundProgressionService`

Owns automatic (and explicit) event advancement. `ProgressionStore` loads the state, `TournamentLogic/TournamentProgression` decides the next step (a pure function: wait, move to a round, start a round, or finish), and this service saves it. Automatic byes are applied here and in `MatchWriter` / `AutomaticByeHandler` (see below).

**`TryAdvanceIfRoundCompleteAsync(connection, tx, tournamentId)`** — used by `MatchResultService` and `TournamentEditService.DropPlayerAsync` before commit. No-ops if the current round still has unfinished matches. Repeats while a generated round is already fully complete (bye-only rounds).

**`GenerateNextRoundAsync`** — the `/ws` `generate-next-round` recovery path. Requires the current round to be complete; otherwise `INVALID_STATE`.

**When the current Swiss round is complete**

1. If `current_round < swiss_rounds_total` — pair the next Swiss round (`SwissPairingEngine.CreateNextRound`), insert matches (byes completed immediately, including lifetime W/bye), bump `current_round`.
2. Else if `top_cut_size >= 2` and at least two non-dropped players remain — rank the field (same order as standings), take `min(topCutSize, active)`, `SingleEliminationBracketEngine.CreateOpeningRound`, mark everyone outside the cut eliminated, set `status = TopCut` and `current_round = 1`.
3. Else — Swiss-only (or not enough players for a cut): set `status = Completed`.

**When the current knockout round is complete**

1. Pair winners in bracket-slot order (`CreateNextRound`).
2. If that next round is the final (`1` match) and `include_third_place_match` is set, also insert a `ThirdPlace` match from the two semifinal losers (skipped when a semi was a bye).
3. After the final is complete — and the 3rd-place match is complete or not required — set `status = Completed`.

Idempotent: if the next round’s matches already exist, it does not pair again.

Knockout pairings run through `AutomaticByeHandler.CollapseDroppedSides` so a dropped winner becomes a bye for the remaining player of that pairing. If that collapse leaves no one, the tournament is completed.

### Automatic byes (`AutomaticByeHandler` + `MatchWriter`)

Byes are never scored by a TO. They are created already complete.

| When | Who gets the bye | Stats |
| --- | --- | --- |
| Swiss pairing, odd active field | Round 1: highest seed number (last in seed order). Later rounds: fewest prior byes, then lowest record, then highest seed number | `wins + 1`, `byes + 1` on the entry and lifetime stats |
| Knockout opening, empty power-of-two slot | The occupied high seed opposite that hole | same |
| Knockout later round, one side dropped | The remaining player of that pairing | same |
| Drop of a player with an unfinished match | Their opponent | same; the match row is rewritten as a bye (`player2` null, winner = opponent) |

`MatchWriter.InsertPlannedMatchesAsync` is the only insert path (create tournament, next Swiss, top-cut seed, next knockout). `IsBye` rows are written completed in the same transaction. `CompleteMatchAsByeAsync` is the drop path.

`record-match-result` rejects bye rows (`player2` is null). `TryAdvanceIfRoundCompleteAsync` loops so a round that is already complete after those byes still generates the next round (or finishes the event).

### `TournamentEditService`

Mid-event mutation for Manage Tournament edit mode.

**`UpdateTournamentAsync`**

- Name required.
- Completed events cannot be edited.
- While status is `Swiss`: Swiss rounds cannot drop below the already-generated `current_round`; top cut cannot be `1` or larger than remaining (non-dropped) players; 3rd-place flag is writable.
- After top cut starts, only the name is applied — Swiss/top-cut/3rd-place stay as stored.

**`DropPlayerAsync`**

- Marks `tournament_entries.is_dropped = 1`.
- Incomplete matches involving that entry become a bye for the opponent (`player2` null, winner = remaining player, opponent `wins`/`byes` incremented, lifetime stats updated).
- If the event is still in Swiss and `top_cut_size` now exceeds the remaining active field, it is clamped down (to the field size, or `0` if fewer than two remain).
- After the bye is written, `TryAdvanceIfRoundCompleteAsync` runs so a drop that finishes a round still pairs the next one.
- Refuses dropping the last remaining player or an already-dropped entry.

**`SwapPlayerAsync`**

- Find-or-create the substitute by username (same identity rules as lifecycle).
- Updates `tournament_entries.player_id` on the existing `entryId`. Historical matches keep that entry, so they show the new name, but finished matches stay on the original player's career record (see `PlayerStatistics`).
- Rejects duplicates already in the same tournament and rejects swapping a dropped slot.

### `DatabaseInitializer`

Not a tournament service, but it owns schema. On startup it runs the SQLite DDL (`CREATE TABLE IF NOT EXISTS` for the five tables) and, via `PRAGMA table_info`, `ALTER TABLE`s older files to add `include_third_place_match`, `is_dropped`, finish-count columns, `players.contact_info`, both per-participant match beyblades columns, and both `played_by` columns. See the root README for the table-by-table layout.

---

## Tournament logic engines

Pure functions. No I/O. They return `PlannedMatch` rows (`Stage`, `RoundNumber`, `BracketSlot`, `Player1EntryId`, `Player2EntryId`, `IsBye`) which lifecycle / progression persist.

### `TournamentFormatPlanner`

`CreateFormat(StartTournamentRequestPayload)` → `TournamentFormat`.

| Input | `StartMode` |
| --- | --- |
| `SwissRoundsTotal == 0` | `SingleElimination` — `TopCutSize` must equal player count (≥ 2) |
| `SwissRoundsTotal > 0`, `TopCutSize == 0` | `SwissOnly` |
| `SwissRoundsTotal > 0`, `TopCutSize ≥ 2` | `SwissThenTopCut` — top cut cannot exceed the field, cannot be 1 |

`IncludeThirdPlaceMatch` is copied from the request onto `TournamentFormat` and persisted on create/update. `RoundProgressionService` consumes that flag when it generates the final knockout round.

### `SwissPairingEngine`

- **`CreateRoundOne`** — order by seed, bye to the last seed if odd, then first half vs second half (`1` vs `n/2+1`, …).
- **`CreateNextRound`** — bye first if odd (fewest prior byes, then lowest record, then highest seed number). Remaining field is ordered by wins, fewer losses, point differential, points given, seed. Each player is paired with the first remaining opponent they have not already faced; if everyone is a rematch, a rematch is allowed rather than leaving someone unpaired.

Active players only (`!IsEliminated && !IsDropped`). Dropped bladers are skipped; an odd remaining field still receives a bye. Needs at least two.

### `SingleEliminationBracketEngine`

- **`CreateOpeningRound`** — pad to the next power of two with standard seed placement (`[1,8,4,5,2,7,3,6]` for 8). Empty seeds sit opposite high seeds and become byes. `player1` is always the occupied side.
- **`CreateNextRound`** — winners of slots 1+2, 3+4, … Need an even number of completed matches.
- **`CreateThirdPlaceMatch`** — the two semifinal losers.

Input order is strongest-first: final Swiss standings for a top cut, or initial seed order for direct elimination.

Supporting types: `TournamentPlayerState` (entry, seed, W/L/byes/points, eliminated), `OpponentPair` (unordered pair of entry ids), `PlannedMatch`, `CompletedBracketMatch`.

---

## Socket contracts

C# records in `SocketMessage/` are the protocol source of truth.

| File | Contents |
| --- | --- |
| `SocketEnvelope.cs` | `Type`, `RequestId`, `Payload` |
| `SocketMessageTypes.cs` | Canonical `type` strings |
| `SocketContractValues.cs` | Status / stage / next-match / change-type constants |
| `SocketRequestPayloads.cs` | Client → server bodies |
| `SocketResponsePayloads.cs` | Server → client bodies |
| `TournamentContracts.cs` | `TournamentSnapshot` and nested records |
| `PlayerContracts.cs` | Profile / record / list item (player-management messages) |

Keep new message names in `SocketMessageTypes` rather than string literals in handlers. `CreatedTournamentResult` lives in `SocketResponsePayloads.cs`.

---

## Configuration

`BeybladeTournamentServer/appsettings.json`:

- `Port` — listen port (5001). `Program.cs` always binds `0.0.0.0`.
- `Angular:BuildPath` — static root relative to process CWD (`../www/browser`).
- `ConnectionStrings:TournamentDb` — SQLite path (`Data Source=beyblade.db`).
- `RestTarget:Ip` / `RestTarget:Port` — Outbound REST host and port (default `localhost:9001` from `appsettings.json`; browser SETTINGS can override at runtime).

`Properties/launchSettings.json` and `appsettings.json` default to port **5001**. Root npm scripts use `--no-launch-profile`. Run from the csproj directory so `www` and `beyblade.db` resolve.

```bash
dotnet run --project server/BeybladeTournamentServer/BeybladeTournamentServer.csproj --no-launch-profile
```

From the repository root, `npm start` performs the required build order: it builds the C# server first (regenerating the TypeScript socket contracts), builds Angular into `server/www`, and then starts the server. If running the steps manually, build the server before `npm run client:build`.

### QuackStudio-created tournament entrants

The shared `BeybladeStream.Contracts` `CreateTournamentRequest` accepts each entrant's `username`, `platform`, full `combo`, and optional `displayName`. QuackStudio sends the full submitted combo unchanged and derives `displayName` from the part before the Beyblade X ratchet token (for example, `Wizard Rod 5-70 Ball` becomes `Wizard Rod`). The full combo and the display name are stored on the individual tournament entry, so a later submission from the same chatter does not rename entries in an older tournament. The REST integration contract package is version `1.1.0`.
