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

Swiss progression
Tournament status = Swiss

If current Swiss round is not the final Swiss round:
    Generate next Swiss pairings.
    Increment current_round.

If current Swiss round is final and top_cut_size = 0:
    Mark tournament Completed.

If current Swiss round is final and top_cut_size > 0:
    Load final standings.
    Select the top top_cut_size players.
    Seed them by final standing rank.
    Create opening TopCut bracket matches.
    Set tournament status = TopCut.
    Set current_round = 1.
Direct-elimination progression
Tournament status = TopCut
current_round = 1

Create opening bracket at tournament creation.
Persist byes as completed matches.
Once all matches in the round are complete:
    Generate the next TopCut round from winners.

When two semifinal matches are complete:
    Generate the final.
    If includeThirdPlaceMatch = true:
        Generate the ThirdPlace match from semifinal losers.

When final is complete:
    If no third-place playoff exists, mark tournament Completed.
    If a third-place playoff exists, wait until it is also complete.