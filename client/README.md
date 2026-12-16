# Beyblade Tournament Client (Angular 21)

Angular 21 web client for creating tournaments, entering match scores, viewing live Swiss standings and single-elimination brackets, and reviewing past tournaments.

## Project Goals & Socket Integration

The Angular client hosts and manages tournaments over WebSockets using:

- **`WebSocketService`** (`client/src/services/web-socket.service.ts`): Manages the WebSocket connection lifecycle, handles reconnection logic, and exposes `ConnectionStatus` observable for UI state.
- **`TournamentService`** (`client/src/services/tournament-service.ts`): Provides tournament CRUD operations and real-time event handling via the WebSocket connection.

The client uses generated TypeScript interfaces from **`src/generated/socket-message/`** as the single source of truth for all socket message types (e.g., `SocketEnvelope<TPayload>`, `TournamentSummary`, `TournamentMatch`, `PlayerProfile`, `PlayerRecord`). The obsolete `src/model/` types have been retired and cleaned up.

## Routed Pages & Bracket/Management Components

### Implemented Angular Pages/Routed Components

- **`app-root`** (`client/src/app/app.ts`): Main application shell with navigation tabs for:
  - Bracket Page (`/bracket`)
  - Manage Tournament (`/manage-tournament`)
  - Manage Players (`/manage-players`)
  - Tournament History (`/history`)

- **Bracket Page** (`client/src/components/pages/bracket/bracket.component.ts`): Displays active tournament selector, Swiss standings, and top-cut bracket. Handles match result saving for both Swiss and Top Cut stages.

- **Swiss Display Component** (`client/src/components/pages/bracket/swiss/swiss-display.component/swiss-display.component.ts`): Renders Swiss round groups with match pairings, organized by round number.

- **Swiss Row Component** (`client/src/components/pages/bracket/swiss/swiss-row.component/swiss-row.component.ts`): Individual match row for Swiss stage with edit/save/cancel functionality and draft score tracking.

- **Top Cut Component** (`client/src/components/pages/bracket/top-cut.component/top-cut.component.ts`): Single-elimination bracket view with utility logic in `bracket.util.ts`. Supports bracket visualization, table view mode, score entry, winner selection, and undo functionality.

- **Manage Tournament Component** (`client/src/components/pages/manage-tournament/manage-tournament.component.ts`): Tournament configuration and management UI including player roster management, format settings (Swiss rounds, top cut size, third place match option), and tournament start workflow.

- **Active Tournament Selector** (`client/src/components/shared/active-tournament-selector.component.ts`): Dropdown selector for choosing active tournament from the list of available tournaments.

### Planned Features (Step 5)

- End-to-end `record-match-result` round-trip persistence (sending match results to server and receiving confirmation via socket events)
- Remaining UI/route polish for manage-players page
- Any remaining bracket/standings view refinements

## Step 5 Notes

### Currently Wired on Client

- WebSocket connection management via `WebSocketService` with automatic reconnection logic
- Tournament service operations including:
  - `record-match-result` payload construction and sending to server
  - Tournament detail fetching (`getTournament`) with matches and standings
  - Active tournaments listing (`getActiveTournaments`)
  - Player management (`createPlayer`, `updatePlayer`, `getPlayers`)
  - Match stage generation (`generateNextRound`)
  - Next match status retrieval (`getNextMatch`)
  - Tournament state updates via socket events (`tournamentCreated`, `tournamentState`, `tournamentChanged`)

### Depends on Backend Step 5 Work

- Server-side handling of `record-match-result` requests and broadcasting tournament change events
- Proper validation and error handling for all socket message types
- Any new endpoints or message types added in backend Step 5 must be reflected in the generated TypeScript interfaces

## Current Code Structure

