# Beyblade Tournament Server (.NET C#)

ASP.NET Core backend responsible for authoritative tournament state, socket/hub broadcasts, MySQL persistence, and hosting the compiled Angular 21 client.

## Responsibilities
- **Socket / Hub Layer:** Maintain real-time connections with connected clients and broadcast match updates, standings changes, and round transitions.
- **Persistence (MySQL):** Read and write tournaments, players, matches, and standings so active and historical tournaments are preserved.
- **Tournament Rules & Validation:** Validate inputs and scores, compute player records (`wins`, `losses`, `points_given`, `points_received`), generate Swiss pairings, handle byes, and seed the single-elimination top cut.
- **Client Hosting:** Serve static Angular build assets and SPA fallback routing from the server.

## Planned Data Entities (MySQL)
- `tournaments` — name, status (`Draft`, `Swiss`, `TopCut`, `Completed`), `swiss_rounds_total`, `current_round`, `top_cut_size` (default `8`), timestamps.
- `tournament_players` — per-tournament player `username`, `seed`, `wins`, `losses`, `byes`, `points_given`, `points_received`, `is_eliminated`.
- `matches` — `tournament_id`, `stage` (`Swiss`, `SingleElim`), `round_number`, `bracket_slot`, `player1_id`, `player2_id` (nullable for bye), `winner_id`, `player1_points`, `player2_points`, `is_completed`, `completed_at`.

## Checklist
- [X] Fix template build errors (`Program.cs` missing `Endpoints` namespace, `CampaignSocketService.cs` missing `Models` / `Match` and `volatile` type rules).
- [X] Confirm working socket connection between server and client.
- [ ] Configure MySQL connection and read/write test.
- [ ] Serve Angular 21 build output from ASP.NET Core.
- [ ] Implement tournament creation, match result recording, Swiss pairing, standings calculation, and single-elimination bracket progression.
- [ ] Expose endpoints/queries for active tournament progress and past tournaments.