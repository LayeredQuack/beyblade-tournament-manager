# Beyblade Tournament Client (Angular 21)

Angular 21 web client for creating tournaments, entering match scores, viewing live Swiss standings and single-elimination brackets, and reviewing past tournaments.

## Planned Components & Services
- **Socket Service:** Manages connection lifecycle, reconnects, and real-time events from the C# server.
- **Tournament Creation View:** Configure tournament settings (Swiss round count, top-cut size defaulting to `8`) and submit player usernames.
- **Live Tournament Board:** Display current round, pairings, player standings (`W`/`L`, points given, points received), and the single-elimination top bracket.
- **Match Result Input:** Submit match winner and point scores for each side, advancing round state on the server.
- **Tournament History View:** Browse completed/past tournaments and inspect final standings and match records.

## Checklist
- [X] Verify socket connection against the C# server.
- [ ] Confirm client loads cleanly when hosted by the C# server.
- [ ] Build tournament creation form and player username input.
- [ ] Build live round pairings, match score submission UI, and standings table.
- [ ] Build single-elimination top-cut bracket view.
- [ ] Build past tournaments list and read-only tournament summary view.