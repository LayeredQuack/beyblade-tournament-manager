# Beyblade Tournament Manager

Real-time Beyblade tournament runner built with an **ASP.NET Core (C#)** backend, an **Angular 21** client, and **MySQL** persistence.

## Core Goals
- Start a tournament, configure Swiss rounds and top-cut size (default `8`), and enter player usernames.
- Pair opponents for Swiss rounds with rematch avoidance and bye handling.
- Track player wins, losses, points given, points received, and point differential.
- Seed top Swiss finishers into a single-elimination bracket to crown a champion.
- Record match winners and scores, persist everything to MySQL, advance rounds, and push live updates over sockets.
- View active tournament progress and browse past tournament data.

## Shared Socket Contract & TypeScript Generation
- **C# as Source of Truth:** WebSocket message envelopes, payloads, message names, and status/stage constants are defined in C# under `server/BeybladeTournamentServer/SocketMessage/` rather than duplicated by hand in Angular.
- **Generated TypeScript Client Types:** Generate TypeScript interfaces and constants from the C# socket contract definitions into the Angular client so the frontend consumes generated types directly without redefining wire contracts.
- **Consistent JSON Casing:** Ensure C# JSON serialization casing (such as camelCase) aligns with the generated TypeScript types and WebSocket message handlers so requests, responses, and broadcasts serialize and deserialize cleanly on both ends.

## Project Layout
- `server/BeybladeTournamentServer/` — ASP.NET Core backend, socket/hub layer, MySQL data access, and static SPA hosting.
- Angular client directory — Angular 21 UI, socket client service, tournament views, and bracket/history screens.

## Current Status & Roadmap
- [ ] **Step 1 — Baseline & Hosting:** Fix C# build errors, verify socket connection, connect MySQL read/write, and serve the Angular client from the C# server.
- [ ] **Step 2 — Tournament Creation & Board:** Build username entry, round/top-cut configuration, and live board views in Angular 21.
- [ ] **Step 3 — Tournament Engine:** Implement Swiss pairing, tie-breakers, match score persistence, round advancement, and single-elimination top cut.
- [ ] **Step 4 — History & Polish:** Add past tournament archive/detail views and refine workflows.

## Working with Local AI (Aider + `qwen3:9B`)
- Keep prompts focused on one file or one small task at a time.
- Reference the relevant `README.md` and current build/test output so edits stay aligned with the plan.