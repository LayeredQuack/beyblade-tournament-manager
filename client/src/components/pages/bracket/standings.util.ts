import type { TournamentStanding } from '../../../generated/socket-message';

/** Shared client comparator for the tournament standings tie-break sequence. */
export function compareTournamentStandings(a: TournamentStanding, b: TournamentStanding): number {
  if (a.player.isDropped !== b.player.isDropped) return a.player.isDropped ? 1 : -1;
  if (a.player.isEliminated !== b.player.isEliminated) return a.player.isEliminated ? 1 : -1;
  if (b.wins !== a.wins) return b.wins - a.wins;
  if (b.threePointFinishes !== a.threePointFinishes) return b.threePointFinishes - a.threePointFinishes;
  if (b.twoPointFinishes !== a.twoPointFinishes) return b.twoPointFinishes - a.twoPointFinishes;
  if (b.onePointFinishes !== a.onePointFinishes) return b.onePointFinishes - a.onePointFinishes;
  const diff = (b.pointsGiven - b.pointsReceived) - (a.pointsGiven - a.pointsReceived);
  if (diff !== 0) return diff;
  if (b.pointsGiven !== a.pointsGiven) return b.pointsGiven - a.pointsGiven;
  return a.player.seed - b.player.seed;
}

export function sortTournamentStandings(entries: TournamentStanding[]): TournamentStanding[] {
  return [...(entries ?? [])].sort(compareTournamentStandings);
}
