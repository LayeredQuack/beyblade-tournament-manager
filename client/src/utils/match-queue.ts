import type { TournamentMatch, TournamentSnapshot } from '../generated/socket-message';

/** Matches being played now, by stadium. The server decides who plays where. */
export const playingNow = (snapshot: TournamentSnapshot): TournamentMatch[] =>
  snapshot.matches
    .filter((match) => !match.isCompleted && match.stadium !== null)
    .sort((a, b) => a.stadium! - b.stadium!);

/** Matches waiting for a stadium, next one first. */
export const waitingMatches = (snapshot: TournamentSnapshot): TournamentMatch[] =>
  snapshot.matches
    .filter((match) => !match.isCompleted && match.queuePosition !== null)
    .sort((a, b) => a.queuePosition! - b.queuePosition!);

/** What one blader needs to know right now. */
export type BladerStatus =
  | { kind: 'playing'; match: TournamentMatch; stadium: number }
  | { kind: 'queued'; match: TournamentMatch; position: number }
  | { kind: 'bye' }
  | { kind: 'waiting'; openMatches: number }
  | { kind: 'eliminated' }
  | { kind: 'dropped' }
  | { kind: 'finished'; rank: number | null };

export const isIn = (match: TournamentMatch, entryId: number) =>
  match.player1.entryId === entryId || match.player2?.entryId === entryId;

export function bladerStatus(snapshot: TournamentSnapshot, entryId: number): BladerStatus {
  if (snapshot.tournament.status === 'Completed') {
    return { kind: 'finished', rank: snapshot.standings.find((row) => row.player.entryId === entryId)?.rank ?? null };
  }

  const mine = snapshot.matches.filter((match) => isIn(match, entryId));
  const open = mine.find((match) => !match.isCompleted);
  if (open?.stadium) return { kind: 'playing', match: open, stadium: open.stadium };
  if (open?.queuePosition) return { kind: 'queued', match: open, position: open.queuePosition };

  const player = snapshot.players.find((item) => item.entryId === entryId);
  if (player?.isDropped) return { kind: 'dropped' };
  if (player?.isEliminated) return { kind: 'eliminated' };
  if (mine.some((match) => match.isBye && match.roundNumber === snapshot.tournament.currentRound &&
    (match.stage === 'Swiss') === (snapshot.tournament.status === 'Swiss'))) {
    return { kind: 'bye' };
  }
  return { kind: 'waiting', openMatches: snapshot.matches.filter((match) => !match.isCompleted).length };
}
