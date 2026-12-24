# Client (Angular 22)

Standalone Angular SPA that is the tournament floor UI. It does not own pairings, standings, or persistence. It opens a WebSocket to `{page origin}/ws`, sends typed envelopes, and renders the `TournamentSnapshot` the server returns.

The production build is written to `../server/www` (`angular.json` `outputPath`). ASP.NET serves `server/www/browser` plus `/ws`. `ng serve` is only a live-reload path; `proxy.conf.json` forwards `/ws` to port 5001.

Package identity in `package.json` is still `beyblade-stream-tool`. Styles are Bootstrap 5, Less, and `src/styles/tokens.less`. Unit tests run through Vitest (`@angular/build:unit-test`). Coding conventions for this tree live in `AGENTS.md` (signals, native `@if` / `@for`, no `ngClass` / `ngStyle`).

---

## Shell

`src/app/` is the chrome around every page.

| File | Role |
| --- | --- |
| `app.ts` | Root component. On init it calls `WebSocketService.connect()`. Holds the tab list and a `wsStatus` signal. |
| `app.html` | Sticky header: player pages, a second row with the operator pages, connection badge, sound and the cog menu. |
| `app.routes.ts` | Lazy routes. Operator pages use `operatorGuard`, which sends players to `/play`. |
| `app.config.ts` | Application providers (router, HTTP with the operator token, etc.). |

| Label | Path | Who |
| --- | --- | --- |
| My matches | `/play` | Everyone; start page for players |
| Live | `/bracket` | Everyone; score buttons for operators only |
| Bladers | `/bladers`, `/bladers/:id` | Everyone |
| Hall of Champions | `/history` | Everyone |
| Tournament | `/manage-tournament` | Operator |
| Manage bladers | `/manage-players` | Operator |
| Change log | `/changes` | Operator |
| Backups | `/backups` | Operator |

`AccessService` holds the login. The token is kept in `localStorage` and sent again after every reconnect. The guard and the hidden buttons are only for convenience: the server refuses changes from anyone who is not logged in.

---

## Pages

### Bracket (`/bracket`) — `BracketComponent`

This is the table during an event. It binds to `TournamentService` signals (`activeTournaments`, `selectedTournamentId`, `currentTournament`) rather than loading its own copy of state.

**Layout**

1. **Active tournament selector** — choose which in-progress event to score.
2. **Standings** (left column) — ranked table of bladers: display name, username, W-L, points given, Active/Eliminated badge. Sort matches the server (elimination, wins, 3/2/1 finishes, differential, points given, seed). Eliminated rows are dimmed.
3. **Match area** (right column) — Swiss *or* top cut, chosen by `isEliminationStage`:
   - status is `TopCut`, **or**
   - `swissRoundsTotal === 0` (direct elimination), **or**
   - any snapshot match has a non-Swiss `stage`.
   A completed Swiss-only event stays on the Swiss view. A Swiss-then-top-cut event switches when the snapshot includes knockout matches / `status = TopCut`.

**What it does**

- On init, reconnects the socket if needed and re-requests the selected tournament’s snapshot.
- Swiss rows and top-cut matches both enter scores through `ScoreEntry`, which saves points and 3/2/1 finish counts.
- A failed save is shown on the match it belongs to. Loading problems surface as a dismissible alert.

`includeThirdPlaceMatch` is passed through from the tournament summary. There is no Generate Next Round control: `record-match-result` (and a drop that byes out the last unfinished match) returns a snapshot that already contains the next round or the seeded top cut.

### My matches (`/play`) — `MyMatchesComponent`

A player picks their name once and then sees their next match, stadium, place and results. `utils/match-queue.ts` works out who is playing and who is waiting.

### Bladers (`/bladers`), Change log (`/changes`) and Backups (`/backups`)

`BladersComponent` and `BladerProfileComponent` show the public profiles. `ChangeLogComponent` lists every change to an event and undoes the newest. `BackupsComponent` makes, downloads and restores backups; after a restore every open screen reloads.

### Manage Tournament (`/manage-tournament`) — `ManageTournamentComponent`

Registration desk and in-event editor. A styled **CREATE TOURNAMENT / EDIT TOURNAMENT** toggle chooses the mode. The shared Active Tournament selector is **not** used here.

**Create mode**

1. **Tournament Setup** — name, Swiss rounds, top-cut size, 3rd-place checkbox, Direct KO preset, live format summary, Start button.
2. **Player Roster** — add/remove usernames before the event exists.

Start sends `start-tournament` (including `includeThirdPlaceMatch`).

**Edit mode**

1. **Active tournament dropdown** — load one in-progress event into the same Setup + Roster cards.
2. **Tournament Setup** — name always editable. Swiss rounds cannot go below the already-generated round. Top cut and 3rd-place are editable while status is `Swiss` and lock once top cut starts.
3. **Player Roster** — no add. **Drop** marks `isDropped` and converts any unfinished match into a bye for the opponent. **Swap** substitutes a different player onto the same `entryId` (inline username/display form).

**Format summary** (client-side preview of what the server planner will accept):

- Swiss rounds `0` → `Direct Single Elimination (N bracket slots)`.
- Top cut `≥ 2` → `Swiss (R rounds) -> Top N Cut`.
- Otherwise → `Swiss Only (R rounds)`.

**Validation before start**

- Socket must be connected; at least two players; non-empty name; Swiss ≥ 0; top cut ≥ 0.
- Direct elimination requires `topCutSize === playerCount`.
- Swiss with top cut `1` is rejected.
- If top cut is typed larger than the roster, the page asks whether to keep Swiss with a smaller cut or skip Swiss. The event cannot start until one is chosen.
- Direct KO preset sets Swiss to `0` and top cut to `max(2, roster size)`. Adding/removing players while in that mode keeps top cut equal to roster size.

**Save** (edit) sends `update-tournament`. Drop sends `drop-tournament-player`. Swap sends `swap-tournament-player`. Usernames are lowercased. After `tournament-created` or `tournament-state` the form refreshes from the snapshot.

### Manage Players (`/manage-players`) — `ManagePlayersComponent`

Player directory. This is the only place new bladers are registered. Manage Tournament only picks from this list.

**Layout**

1. **Create Player** — username (required), display name (defaults to username), profile picture (**optional**). Submit works with no photo; the table shows initials until a picture is added later.
2. **Search** — filters the loaded list by username or display name (case-insensitive substring).
3. **Sortable table** — every column header toggles asc/desc. Default sort is username ascending. Columns: photo, id, username, display name, events played, titles, match W/L, byes, points for/against, created, edit.
4. **In-row edit** — same pattern as `SwissRowComponent`. 📝 enters edit mode; display name becomes an input; **Add photo** / **Change photo** / **Remove photo**; **SAVE** / **CANCEL**. Username is identity and cannot be changed. Lifetime stats are read-only.

**What it does**

- On init, reconnects the socket if needed and sends `get-players` (`includeRecords: true`).
- Create sends `create-player`. `profilePictureUrl` is `null` when no file was chosen. If a file was chosen, it is uploaded first over `POST /api/uploads/profile-picture`, then the returned URL is sent on the socket.
- Save sends `update-player` with the current display name and picture URL (`null` clears the photo). A newly chosen file is uploaded over HTTP first.
- `PlayerService` upserts the row on `player-created` / `player-updated`.
- Offline: warning alert; table stays empty until `/ws` is connected.

---

## Core components

```
src/components/
├── pages/
│   ├── bracket/
│   │   ├── bracket.component.*
│   │   ├── score-entry.ts            score being entered; used by both stages
│   │   ├── scoring.util.ts
│   │   ├── swiss/
│   │   │   ├── swiss-display.component/
│   │   │   └── swiss-row.component/
│   │   └── top-cut.component/
│   │       ├── top-cut.component.*
│   │       ├── bracket.util.ts
│   │       └── player.adapter.ts
│   ├── manage-tournament/
│   └── manage-players/
│       ├── player-create-form.component.*
│       └── player-row.component/
├── shared/
│   ├── active-tournament-selector.component.*
│   ├── player-avatar.component.ts
│   └── player-picker.component.ts
```

### `ActiveTournamentSelectorComponent`

Shared dropdown of `TournamentSummary` rows. Inputs: tournament list, selected id, whether to show an “open bracket” router link, empty-state hint. Emits `tournamentSelected` as `number | null`. Used on **Bracket**. Manage Tournament has its own edit-mode dropdown so create mode is not tied to the shared selector.

### `SwissDisplayComponent`

Groups snapshot matches whose `stage` is `Swiss` into rounds, sorted by round then bracket slot. Each round is marked complete when every match in it is completed. If the last present round is complete and another Swiss round is still allowed by `swissRoundsTotal`, it appends an empty placeholder round (no matches yet — pairing still has to come from the server).

Renders one `SwissRowComponent` per match.

### `PlayerRowComponent` (`tr[app-player-row]`)

Per-player directory editor. Same edit-mode pattern as the Swiss score row.

- Displays photo (or initials), id, username, display name, lifetime record, and created timestamp.
- Edit mode holds `draftDisplayName` plus a draft picture. An `effect` resets the draft from the current item whenever the row is not editing.
- Photo is optional. **Add photo** / **Change photo** pick a JPEG/PNG/WebP/GIF (≤ 2 MB) and preview it locally; **Remove photo** clears it. Upload happens only on SAVE, and only if a new file was chosen.
- **SAVE** validates with `username-validation.ts` and emits `PlayerDisplayNameSaveEvent` (player id, display name, picture URL or `null`). The parent sends the socket call.
- **CANCEL** restores the draft and emits the player id.

### `ScoreEntry` (`pages/bracket/score-entry.ts`)

One result being entered: both scores and finish counts, whether it is being saved, and what went wrong. It starts from the saved result, refuses ties, locks while saving, and keeps the score if the save fails. `save()` returns `true` only once the server has saved it.

### `SwissRowComponent`

One Swiss battle. Shows both bladers (or `Bye`) and the score. **Enter result** / **Correct** opens a `ScoreEntry`; the editor closes only when the server has saved it. Byes are not editable.

### `TopCutComponent`

Single-elimination view with two modes: **bracket** and **list**.

- The bracket is always built from the server's matches (`bracket.util.ts`); the client never advances anyone itself.
- `playerNumber` maps the visible side of a match to the server's player 1 or 2, which can be the other way round.
- Half-entered scores survive other people's updates, unless someone else records that match first.

---

## Services

### `WebSocketService`

Transport only. Connects to `ws:` or `wss:` on the page host + `/ws`. Exposes:

- `status$` — `connecting` | `connected` | `disconnected` | `error`
- `messages$` — raw text frames
- `send` / `sendJson`
- `connect` / `disconnect`

If the socket closes while reconnect is enabled, it waits 3 seconds and opens again. The root `App` component starts the connection; pages also call `connect()` so a late navigation still attaches.

### `SocketCommandService`

Sends every change (results, combos, settings, players). Each gets its own `requestId`, so the caller gets a `CommandResult` for exactly that save: `{ ok: true }` or `{ ok: false, message }`. It never rejects. Being offline, losing the connection, or no answer within 8 seconds (which also reconnects) all count as failed.

### `PlayerService`

Directory facade. Holds:

| Signal | Contents |
| --- | --- |
| `players` | `PlayerListItem[]` from `players-loaded` |
| `totalCount` | Server total (before client-side search) |
| `connectionStatus` | Mirror of the socket status |

**Outgoing:** `requestPlayers(search?)` → `get-players`; `updatePlayer` → `update-player`; `createPlayer` → `create-player`. Picture URL may be `null` on create or update.

`ProfilePictureService` uploads files to `POST /api/uploads/profile-picture` and is used by the create form and the player row. It is not required to create a player.

**Incoming:** `players-loaded` replaces the list; `player-updated` / `player-created` upsert the row; `error` pushes onto `errors$` unless it answers a specific save. On connect it automatically requests the full directory.

### `TournamentService`

Application facade over the protocol. Holds the signals both pages read:

| Signal | Contents |
| --- | --- |
| `activeTournaments` | `TournamentSummary[]` from `active-tournaments-loaded` |
| `selectedTournamentId` | Currently focused event |
| `currentTournament` | Full `TournamentSnapshot` |
| `connectionStatus` | Mirror of the socket status |

Also exposes `tournamentCreated$`, and `errors$` for loading problems. The change methods below return a `CommandResult` from `SocketCommandService` instead.

**Outgoing**

- `requestActiveTournaments()` → `get-active-tournaments`
- `requestTournamentDetail(id)` → `get-tournament` with matches and standings included
- `selectTournament(id)` — sets the signal and loads detail (or clears)
- `startTournament(input)` — validates names/roster (see `username-validation.ts`), lowercases usernames, rejects duplicates, may coerce oversized top cut into direct elimination, then sends `start-tournament` (including `includeThirdPlaceMatch`)
- `updateTournament(input)` → `update-tournament`
- `dropTournamentPlayer(tournamentId, entryId)` → `drop-tournament-player`
- `swapTournamentPlayer(input)` → `swap-tournament-player`
- `saveMatchResult(input)` → `record-match-result` (points + optional finish counts; the server, not the client, decides the winner)

On connect it automatically requests the active list and, if a tournament is already selected, that snapshot.

**Incoming**

| `type` | Effect |
| --- | --- |
| `active-tournaments-loaded` | Replace the list; auto-select the previous id or the first row; load detail |
| `tournament-created` | Prepend a summary, select it, reload list + detail, notify subscribers |
| `tournament-state` | Replace `currentTournament` and upsert that summary in `activeTournaments` |
| `tournament-changed` | Same as state if a snapshot is present |
| `error` | Push `payload.message` onto `errors$`, unless it carries a `requestId` (then the save that caused it reports it) |

`generate-next-round` is in the generated contracts but this service never sends it. The server auto-advances after the last score of a round; the socket type remains as a recovery command.

---

## Validation and generated contracts

`src/utils/username-validation.ts` is the client copy of the server name rules: 1–32 characters, letters/numbers/space/`_-.`. Usernames are lowercased before send. Display name falls back to the username.

`src/generated/socket-message/index.ts` is produced from the C# `SocketMessage` folder when the server builds (`scripts/generate-socket-ts.mjs`). Do not edit it by hand. Skip generation with `dotnet build … -p:SkipTypeGen=true`. These interfaces are the only shared model; there is no `src/model/`.

---

## Scripts

From this directory: `npm start` (`ng serve` + `/ws` proxy), `npm run build` (production → `../server/www`), `npm run watch`, `npm test`.

From the repository root: `npm run client:install`, `client:start`, `client:build`, `client:watch`, `client:test`. `npm start` at the root builds this client and then runs the .NET host.
