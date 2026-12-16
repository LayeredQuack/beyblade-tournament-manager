# Beyblade Tournament Manager

Real-time Beyblade tournament runner built with an **ASP.NET Core (C#)** backend, an **Angular 21** client, and **SQLite** persistence.

## Project Overview & Goals

- Start a tournament, configure Swiss rounds and top-cut size (default `8`), and enter player usernames.
- Pair opponents for Swiss rounds with rematch avoidance and bye handling.
- Track player wins, losses, points given, points received, and point differential.
- Seed top Swiss finishers into a single-elimination bracket to crown a champion.
- Record match winners and scores, persist everything to SQLite, advance rounds, and push live updates over sockets.
- View active tournament progress and browse past tournament data.

## How WebSockets & the Database Work Together

### WebSocket / Hub Layer
The server maintains real-time connections with connected clients via `/ws` endpoint using `SocketEnvelope<TPayload>` with `JsonNamingPolicy.CamelCase`. The hub broadcasts match updates, standings changes, and round transitions.

### Persistence (SQLite)
- **Tournaments** — stores tournament metadata and state (name, status, swiss rounds total, current round, top cut size, timestamps).
- **Tournament Entries** — stores player entries per tournament with stats (username, seed, wins, losses, byes, points given/received, is eliminated).
- **Matches** — stores match results and progression data (tournament ID, stage, round number, bracket slot, players, winner, scores, completion status).

### Storage & Query Patterns
- Tournament snapshots (summary, players, standings, matches) are stored and queried for client broadcasts.
- Matches are persisted with stage (`Swiss`, `TopCut`, `ThirdPlace`) to track progression through Swiss rounds then top cut bracket.
- Standings are calculated from player records (wins, losses, points given/received, point differential).

## Implemented vs. Planned (Including Step 5)

### Completed Work
- [x] Fix template build errors (`Program.cs` missing `Endpoints` namespace, `CampaignSocketService.cs` missing `Models` / `Match` and `volatile` type rules).
- [x] Confirm working socket connection between server and client.
- [x] Serve Angular 21 build output from ASP.NET Core.
- [x] Implement tournament creation, match result recording, Swiss pairing, standings calculation, and single-elimination bracket progression.
- [x] Expose endpoints/queries for active tournament progress and past tournaments.

### Step 5 Implementation Notes
The Angular client already sends `record-match-result` requests to the server. The following work remains:

- **Server-side handling** of `record-match-result` requests in `Program.cs` and `TournamentStoreService.cs`.
- **Contract tightening** — verify all socket message types are properly handled with appropriate validation and error responses.
- **End-to-end testing** — ensure full round-trip persistence for match results, tournament state updates, and WebSocket broadcasts.

### Planned Features (Step 5)
- End-to-end `record-match-result` round-trip persistence (sending match results to server and receiving confirmation via socket events).
- Remaining UI/route polish for manage-players page.
- Any remaining bracket/standings view refinements.

## Database Notes & Repository Structure

### SQLite Setup
The server uses SQLite for persistence (configured in `DatabaseInitializer.cs`). The initializer ensures required columns exist, including the `include_third_place_match` column on tournaments table.

### How To Run
## Build Client
cd client
npm install
ng build

## Run Server
cd server/BeybladeTournamentServer
dotnet run --project BeybladeTournamentServer.csproj

### Directory Tree
