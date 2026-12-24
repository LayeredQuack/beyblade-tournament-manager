# Beyblade Tournament Manager

A local **Beyblade X** tournament runner. One browser, one ASP.NET process, and one SQLite file are enough to register a roster, pair Swiss rounds, record scores (including 3/2/1-point finishes), and play a single-elimination top cut.

The Angular SPA is served by the ASP.NET server; operator commands and live snapshots use JSON over the WebSocket at `/ws`. REST allows external tools to create tournaments, and Tournament Manager reports round winners and upcoming matchups to a configured integration service. QuackStudio is one proprietary integration and is not included in this repository. The server remains the system of record for pairings, results, and tournament persistence.

| Layer | Stack | Responsibility |
| --- | --- | --- |
| **Client** | Angular 22 (standalone components, signals, Less, Bootstrap 5 / ng-bootstrap) | Setup UI, Swiss score entry, standings, top-cut bracket |
| **Server** | ASP.NET Core on .NET 10 (`BeybladeTournamentServer`) | Tournament rules, SQLite, `/ws` protocol, hosts the built SPA |
| **Database** | SQLite (`beyblade.db`) | Players, tournaments, entries, matches, lifetime stats |

The production Angular build lands in `server/www`. The .NET host serves `server/www/browser` with SPA fallback, so a single process on port **5001** is the full app.

See [client/README.md](client/README.md) for pages and components, and [server/README.md](server/README.md) for C# services.

---

## Intent

Run a local event without accounts, cloud, or a separate database server:

- Create a named tournament with a roster of bladers.
- Choose Swiss-only, Swiss then top cut, or direct single elimination.
- Edit an in-progress event: name, remaining Swiss rounds, top-cut size, 3rd-place flag.
- Drop a blader (unfinished opponent receives a bye) or swap a roster slot for a substitute.
- Record match scores as they happen; the server owns winners, standings, career stats, and automatic round advancement.
- Keep everything on disk so the event can be resumed after a restart.

The product is a **match organizer**, not a streaming overlay. Manage bladers is the player directory: register bladers with username, display name, and optional contact info, optionally a photo, then edit contact info or the photo later. Manage Tournament only adds already-registered players to a roster. Tournament History is a nav tab only. The server still find-or-creates by username when starting or swapping, so older clients keep working.

---

## Players and the operator

Everyone who opens the app sees the player pages: **My matches**, **Live**, **Bladers** and **Hall of Champions**. They can look at everything there and change nothing.

The operator logs in with a PIN and also gets **Tournament**, **Manage bladers**, **Change log** and **Backups**, plus the score buttons on the Live page.

1. **First time:** on the computer that runs the server, open the app, click the cog in the top right and choose **Set the operator PIN…** (4 to 12 digits). Only that computer can set the first PIN.
2. **Any other device:** cog, **Operator login…**, enter the PIN. A device stays logged in for 30 days, or until **Log out**.
3. **Players:** cog, **Follow on a phone…** shows a QR code. The Live page shows it too on wide screens. Phones must be on the same network.

Changing the PIN logs out every other device. Forgot it? Choose **Change PIN…** on the host computer; the old one is not needed there. After five wrong tries a device has to wait, longer each time.

The server checks this for every message, so hiding buttons is not what protects the event. The one exception is the REST integration, see [`docs/REST-INTEGRATION.md`](docs/REST-INTEGRATION.md).

## When something goes wrong

- **Wrong score:** use **Correct** on the battle, or **Undo** in the Change log. Undo takes back the newest change with everything it caused, such as a new round, and can go back step by step to the start of the event.
- **Bigger mistakes:** Backups are made at the start of each round and at the end of an event, in a folder next to the database (`beyblade-backups`). The newest 60 are kept. **Restore** replaces *all* data with that backup, and first saves the current data as another backup. Photos are not included.

---

## Features

**Formats** (decided by `swissRoundsTotal` and `topCutSize`):

| Swiss rounds | Top cut | Resulting format |
| --- | --- | --- |
| `> 0` | `0` | Swiss only |
| `> 0` | `≥ 2` | Swiss, then single-elim top cut of that size |
| `0` | `= player count` | Direct single elimination of the whole field |

If the top cut is larger than the roster, the setup page asks whether to keep Swiss with a smaller cut or skip Swiss. A request sent straight to the server is still turned into direct elimination.

**Stadiums**

- Set how many matches can be played at once. The server sends the next matches to free stadiums and the Live page shows who plays where and who is on deck.
- The number can be changed during the event.

**Blader profiles**

- Every blader has a public page with titles, win rate, record against each opponent, favourite combos and past events. Contact info is only sent to operators.

**Swiss**

- Round 1 pairs by seed (first half vs second half). An odd field gives a bye to the last seed.
- Later rounds pair by record (wins, then fewer losses, then point differential, then points given, then seed), avoiding rematches when possible.
- **Automatic byes:** odd Swiss fields, empty knockout slots, a drop that leaves an opponent without a match, and a dropped knockout winner. The server completes those rows immediately (`wins` + `byes`, no score entry). The Swiss table shows a BYE badge and hides edit.
- When the last unfinished match of a Swiss round is recorded (or becomes a bye after a drop), the server pairs the next Swiss round in the same transaction and returns it on that `tournament-state`.

**Top cut**

- Seeds into the next power-of-two bracket from final Swiss standings (same order as the standings table). Empty slots become byes opposite high seeds. Players outside the cut are marked eliminated.
- The 3rd-place playoff flag `includeThirdPlaceMatch` is stored on the tournament and honored when the final is generated: a `ThirdPlace` match is created from the two semifinal losers.
- Finishing the last Swiss round automatically starts top cut when `topCutSize >= 2`. Swiss-only events (`topCutSize = 0`) are marked `Completed` instead.
- Completing a knockout round automatically seeds the next bracket round. Completing the final (and 3rd-place, if any) marks the tournament `Completed`.

**Scoring**

- Ties are rejected. Winner is the higher point total.
- Optional 3/2/1-point finish counts must sum to that player's points when provided; they are standings tie-breakers.
- Standings and career stats are recalculated from the match records after every change, so a corrected score cannot double-count.

**Standings order:** not dropped → not eliminated → wins → 3-pt finishes → 2-pt finishes → 1-pt finishes → point differential → points given → seed.

**What is live on `/ws` today:** start a tournament, list active events, load a snapshot, record a match (which auto-advances the event), update match-specific beyblades for either participant, generate the next round (recovery), update settings, drop a player, swap a player, list players, create a player (contact info and photo optional), and update a player’s display name, contact info, or photo.

All exchanges listed above are dispatched. Tournament mutations broadcast `tournament-changed` snapshots to other connected browsers; read requests and player-directory replies go only to the calling connection. The Bracket UI does not send `generate-next-round` — pairing happens on the server when a round completes. Profile pictures are uploaded over HTTP (`POST /api/uploads/profile-picture`), not `/ws`.

---

## Architecture

```
Browser  --HTTP-->  ASP.NET static files (Angular SPA in server/www/browser)
Browser  --WS /ws-->  Realtime/SocketEndpoint
                        │
                        ▼
                 SocketMessageRouter   operator check, one change at a time, errors, broadcast, reply
                   ├─ TournamentMessages ──► query / lifecycle / result / beyblades / progression / edit services
                   ├─ PlayerMessages ──────► PlayerDirectoryService, BladerProfileService
                   ├─ OperatorMessages ────► OperatorAccess, ChangeLogService, BackupService
                   └─ RestTargetMessages
                        │
                        ▼
                 TournamentDbAccess  →  SQLite  beyblade.db
```

`Program.cs` is the composition root: it registers those services as singletons, runs `DatabaseInitializer` on startup, maps `/ws` and the REST routes, and serves the SPA. There is no MVC/API controller layer.

JSON contracts live in `server/BeybladeTournamentServer/SocketMessage/`. After each server build, `scripts/generate-socket-ts.mjs` rewrites them into `client/src/generated/socket-message/index.ts`. The client has no separate model folder.

```
bb_t_m/
├── client/                            Angular 22 SPA
│   ├── src/app/                       shell, routes, connection badge
│   ├── src/components/pages/          Bracket, Manage Tournament, Manage Players
│   ├── src/services/                  WebSocket, tournament facade, player directory
│   └── src/generated/socket-message/  TypeScript contracts (generated)
├── server/
│   ├── BeybladeStream.Contracts/     reusable REST DTOs and NuGet package
│   ├── BeybladeTournamentServer/      runnable host
│   │   ├── Program.cs                 startup and wiring
│   │   ├── Access/                    operator PIN and logins
│   │   ├── Realtime/                  /ws: routing, one handler per message, broadcasts
│   │   ├── Hosting/                   static files, uploads, version
│   │   ├── Integration/               REST endpoints and outbound updates
│   │   ├── Data/                      SQLite schema
│   │   ├── Services/                  persistence, pairing, scoring
│   │   └── SocketMessage/             protocol source of truth
│   └── www/                           Angular build output
```

---

## Socket communication

Every frame is a `SocketEnvelope<T>` serialized with **camelCase** names:

```json
{
  "type": "start-tournament",
  "requestId": null,
  "payload": { }
}
```

`type` selects the handler. `requestId` is optional and echoed on the reply so a client can correlate in-flight calls. `payload` is the message-specific record.

The client always opens `ws(s)://{page host}/ws`. When the SPA is served by .NET that is port 5001. When `ng serve` is used, `client/proxy.conf.json` upgrades `/ws` to `http://127.0.0.1:5001`. `WebSocketService` reconnects 1.5 seconds after a drop.

### Implemented exchange

| Client → server | Server → client | What happens |
| --- | --- | --- |
| `get-active-tournaments` | `active-tournaments-loaded` | Snapshots of every tournament whose status is not `Completed` |
| `get-tournament` | `tournament-state` | One `TournamentSnapshot` (summary, players, standings, matches) |
| `get-past-tournaments` | `past-tournaments-loaded` | Paged list of completed events |
| `get-next-match` | `next-match-loaded` | Next unfinished match or the current round/tournament status |
| `start-tournament` | `tournament-created` | Find-or-create players, insert entries, pair round 1 or the opening bracket |
| `update-tournament` | `tournament-state` | Rename; raise/lower Swiss (not below generated rounds); change top cut / 3rd-place while still in Swiss |
| `drop-tournament-player` | `tournament-state` | Mark the entry dropped; convert any unfinished match to a bye for the opponent |
| `swap-tournament-player` | `tournament-state` | Substitute a different player onto the same `entryId` |
| `record-match-result` | `tournament-state` | Persist scores, winner, finish counts, entry + lifetime stats |
| `update-match-beyblades` | `tournament-state` | Save multiline beyblades text for the selected `entryId` in one match; each match participant has a separate value |
| `generate-next-round` | `tournament-state` | Pair the next Swiss round (current round must be complete; dropped players are skipped) |
| `get-players` | `players-loaded` | Player directory with lifetime records; optional username/display search |
| `update-player` | `player-updated` | Change display name, contact info, or profile picture; username is not editable |
| `create-player` | `player-created` | Insert a player. `contactInfo` and `profilePictureUrl` may be `null`; both can be updated later |
| `get-blader-profile` | `blader-profile-loaded` | Titles, record, rivals, combos and events of one blader |
| `set-operator-pin` / `operator-login` / `operator-resume` | `operator-logged-in` or `access-state` | Set the PIN, log in with it, or log in again with a saved token |
| `operator-logout` | `access-state` | Forget this device's login |
| `get-tournament-changes` | `tournament-changes-loaded` | The change log of one event, newest first |
| `undo-tournament-change` | `tournament-state` | Take back the newest change |
| `get-backups` / `create-backup` | `backups-loaded` | List backups, or make one now |
| `restore-backup` | `data-restored` | Replace all data with a backup; every screen reloads |

Without a login only `get-active-tournaments`, `get-tournament`, `get-past-tournaments`, `get-next-match`, `get-players`, `get-blader-profile` and the login messages work. Anything else gets the error `OPERATOR_ONLY`.

Unknown `type` → `error` with code `UNSUPPORTED_MESSAGE_TYPE`. Other codes include `VALIDATION_ERROR`, `INVALID_STATE`, `NOT_FOUND`, `INVALID_JSON`, `INVALID_PAYLOAD`, `INTERNAL_ERROR`. Error payload shape:

```json
{ "type": "error", "requestId": null, "payload": { "code": "…", "message": "…", "details": null } }
```

### Snapshot shape

`TournamentSnapshot` is the document both pages render:

- `tournament` — id, name, status (`Swiss` / `TopCut` / `Completed`), Swiss/top-cut settings, 3rd-place flag, player count
- `players` — entry id, player id, username, display name, seed, eliminated flag, dropped flag
- `standings` — rank plus W/L/byes/points/finishes
- `matches` — stage, round, slot, both sides (player2 null = bye), scores, winner, completed flag, and separate `player1Beyblades` / `player2Beyblades` strings

Tournament mutations broadcast `tournament-changed` snapshots to other connected clients; the originating client receives its request-specific response.

---

## Database structure

Connection string: `ConnectionStrings:TournamentDb` (default `Data Source=beyblade.db`). The file is created next to the process working directory — typically `server/BeybladeTournamentServer/beyblade.db`. Schema is applied by `DatabaseInitializer` on startup (`CREATE TABLE IF NOT EXISTS` plus additive `ALTER TABLE` for older files).

Foreign keys are enabled (`PRAGMA foreign_keys = ON`) on every connection.

```
players 1───N tournament_entries N───1 tournaments
   │                  │                     │
   │                  └───────────┐         │
   │                              ▼         ▼
   └──1 player_lifetime_stats   matches (player1 / player2 / winner → entries)
```

**`players`** — identity reused across events.

| Column | Notes |
| --- | --- |
| `id` | INTEGER PK |
| `username` | UNIQUE, stored lowercase, 1–32 chars `[a-z0-9_.-]` |
| `display_name` | 1–32 chars `[A-Za-z0-9 _.-]`; editable via `update-player` |
| `contact_info` | TEXT NULL; optional multiline contact details, up to 500 characters; editable via `update-player` |
| `profile_picture_url` | TEXT NULL. Optional at create. Path under `/uploads/profiles/` after HTTP upload; `null` means initials-only until a photo is added |
| `created_at` | TEXT timestamp |

**`tournaments`** — one event.

| Column | Notes |
| --- | --- |
| `id` | INTEGER PK |
| `name` | Event title |
| `status` | `Swiss`, `TopCut`, or `Completed` |
| `swiss_rounds_total` | `0` means direct elimination |
| `current_round` | Swiss round counter |
| `top_cut_size` | `0` means Swiss-only |
| `include_third_place_match` | INTEGER 0/1; set from create/edit payloads |
| `stadium_count` | How many matches can be played at once |
| `created_at` / `completed_at` | TEXT; `completed_at` nullable |

**`tournament_entries`** — a player's record *in this event*. Unique `(tournament_id, player_id)`.

| Column | Notes |
| --- | --- |
| `id` | INTEGER PK (this is `entryId` on the wire) |
| `tournament_id` / `player_id` | FKs, `ON DELETE CASCADE` |
| `seed` | 1-based order of registration |
| `wins` / `losses` / `byes` | Match record |
| `points_given` / `points_received` | Burst points scored / conceded |
| `three_point_finishes` / `two_point_finishes` / `one_point_finishes` | Tie-breakers |
| `is_eliminated` | Set on knockout-stage losses |
| `is_dropped` | Mid-event withdrawal; skipped by later Swiss pairing |

**`matches`** — one pairing in Swiss or top cut.

| Column | Notes |
| --- | --- |
| `id` | INTEGER PK |
| `tournament_id` | FK cascade |
| `stage` | `Swiss`, `TopCut`, `ThirdPlace`, … |
| `round_number` / `bracket_slot` | Pairing identity inside the stage |
| `player1_entry_id` | Required |
| `player2_entry_id` | NULL for a bye |
| `winner_entry_id` | NULL until completed (byes set immediately) |
| `player1_points` / `player2_points` | Burst totals |
| `player*_three/two/one_point_finishes` | Optional finish breakdown |
| `player1_beyblades` / `player2_beyblades` | TEXT NOT NULL DEFAULT ''; match-specific combo notes for each participant |
| `stadium` | Stadium the match is played at; NULL while it waits |
| `is_completed` / `completed_at` | Bye rows are inserted already complete |

**`tournament_changes`** — the change log: what changed, who did it, and the state before it, which is what Undo restores.

**`player_lifetime_stats`** — career totals keyed by `player_id`. Updated when a match is recorded or a bye is granted. Also tracks `three/two/one_point_lost` (finishes conceded), which are not currently exposed on the snapshot.

---

## Running from the repository root

Prerequisites: **Node.js 20+** and the **.NET 10 SDK**.

```bash
npm run client:install
npm start                 # server build/socket generation → ng build → server on :5001
```

Open **http://localhost:5001**.

Live reload uses two processes: `npm run server:run` (API + `/ws` on :5001) and `npm run client:start` (`ng serve` on :4200, proxies `/ws`). Root `package.json` also defines `client:build`, `client:watch`, `server:build`, and `build`. The root `build` and `start` scripts build the C# server first so the generated TypeScript socket contracts are current before Angular compiles.

Working directory matters for the server: `Angular:BuildPath` is `../www/browser` and SQLite is relative to CWD. `dotnet run --project … --no-launch-profile` uses the csproj directory, which is what you want. The `http` launch profile and root scripts both use **5001**.


## Round progression refactor notes

- Top-Cut bracket state is reconstructed from server match snapshots, including persisted match IDs and completed winners.
- Top-Cut result entry is enabled only for a server-created match. Locally predicted future slots remain read-only until the server creates and broadcasts their match rows.
- Undo is done by the server (`undo-tournament-change`); the client never reverts a result by itself.
- Client standings sorting and finish-point addition use shared utilities.
- Server round-readiness and Top-Cut stage-transition SQL are consolidated, standings SQL tie-break ordering is shared, and mirrored player-stat updates use parameterized helper methods.
- The in-progress drop workflow reuses `AutomaticByeHandler` for pure dropped-side resolution; `MatchWriter` continues to persist byes and voids.
- A server tournament-logic test project covers Swiss byes/rematch fallback, bracket seeding, third-place pairing, and dropped-side bye handling.

Run `npm run server:build` and then `npm run rehearse` before an event. It plays full tournaments against the real server over WebSockets, using temporary databases, and covers late corrections, drops, undo, backups, spectators trying to change things, frozen screens, two operators and a server crash.

Results can be corrected with **Correct** on any finished battle. Changing the winner of a knockout match redraws the later rounds, as long as none of them has been played.

GitHub runs all of these on every push (`.github/workflows/tests.yml`), and Jenkins runs them before it packages a release. Install the client with `npm ci`; with `--legacy-peer-deps` the client tests cannot start.

Run client tests from `client/` with `npm test`. Run server tests from `server/` with `dotnet test BeybladeTournamentServer.sln`.

## REST integration

Tournament creation and outbound REST notifications are documented in [`docs/REST-INTEGRATION.md`](docs/REST-INTEGRATION.md). Reusable REST request/response records live in `server/BeybladeStream.Contracts`. Developers building their own Tournament Manager integrations can reference the project or package it as NuGet; QuackStudio is a separate proprietary application and is not included in this repository.
