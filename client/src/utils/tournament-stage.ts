import type {
  TournamentMatch,
  TournamentPlayer,
  TournamentSnapshot,
} from '../generated/socket-message';

export interface TournamentStage {
  /** Stable key, e.g. "swiss-2" or "cut-1". */
  key: string;
  kind: 'swiss' | 'cut' | 'final';
  /** Full name: "Swiss Round 2", "Quarterfinals". */
  title: string;
  /** Compact name for the stage ladder: "R2", "QF". */
  short: string;
  /** Decorative Japanese title, as on a TV tournament card. */
  kanji: string;
  state: 'done' | 'current' | 'upcoming';
  finished: number;
  total: number;
}

const isStage = (match: TournamentMatch, stage: string) => match.stage.toLowerCase() === stage;

export function cutRoundCount(snapshot: TournamentSnapshot): number {
  const openingSlots = Math.max(
    0,
    ...snapshot.matches
      .filter((match) => isStage(match, 'topcut') && match.roundNumber === 1)
      .map((match) => match.bracketSlot),
  );
  const field = openingSlots > 0 ? openingSlots * 2 : snapshot.tournament.topCutSize;
  return field < 2 ? 0 : Math.ceil(Math.log2(field));
}

export function cutRoundName(round: number, totalRounds: number): Pick<TournamentStage, 'title' | 'short' | 'kanji'> {
  switch (totalRounds - round) {
    case 0:
      return { title: 'Grand Final', short: 'Final', kanji: '決勝戦' };
    case 1:
      return { title: 'Semifinals', short: 'Semis', kanji: '準決勝' };
    case 2:
      return { title: 'Quarterfinals', short: 'Quarters', kanji: '準々決勝' };
    default: {
      const field = 2 ** (totalRounds - round + 1);
      return { title: `Round of ${field}`, short: `Top ${field}`, kanji: '決勝トーナメント' };
    }
  }
}

/** Every stage of the event in order, from round 1 to the final. */
export function tournamentStages(snapshot: TournamentSnapshot): TournamentStage[] {
  const { status, currentRound, swissRoundsTotal } = snapshot.tournament;
  const totalCutRounds = cutRoundCount(snapshot);
  const cutStarted = snapshot.matches.some((match) => isStage(match, 'topcut'));
  const currentKey =
    status === 'Completed' ? null : status === 'TopCut' ? `cut-${currentRound}` : `swiss-${currentRound}`;

  const build = (
    kind: TournamentStage['kind'],
    key: string,
    names: Pick<TournamentStage, 'title' | 'short' | 'kanji'>,
    matches: TournamentMatch[],
    isPast: boolean,
  ): TournamentStage => ({
    kind,
    key,
    ...names,
    finished: matches.filter((match) => match.isCompleted).length,
    total: matches.length,
    state: key === currentKey ? 'current' : isPast ? 'done' : 'upcoming',
  });

  const stages: TournamentStage[] = [];
  for (let round = 1; round <= swissRoundsTotal; round++) {
    stages.push(build(
      'swiss',
      `swiss-${round}`,
      { title: `Swiss Round ${round}`, short: `R${round}`, kanji: `第${round}回戦` },
      snapshot.matches.filter((match) => isStage(match, 'swiss') && match.roundNumber === round),
      status !== 'Swiss' || round < currentRound,
    ));
  }
  for (let round = 1; round <= totalCutRounds; round++) {
    stages.push(build(
      round === totalCutRounds ? 'final' : 'cut',
      `cut-${round}`,
      cutRoundName(round, totalCutRounds),
      snapshot.matches.filter((match) => !isStage(match, 'swiss') && match.roundNumber === round),
      cutStarted && (status === 'Completed' || round < currentRound),
    ));
  }
  return stages;
}

export interface Podium {
  champion: TournamentPlayer;
  runnerUp: TournamentPlayer | null;
  third: TournamentPlayer | null;
}

/** Final placings of a completed tournament, or null while it is still running. */
export function podiumOf(snapshot: TournamentSnapshot): Podium | null {
  if (snapshot.tournament.status !== 'Completed') return null;

  const cut = snapshot.matches.filter((match) => isStage(match, 'topcut'));
  if (cut.length === 0) {
    const [first, second, third] = snapshot.standings;
    return first
      ? { champion: first.player, runnerUp: second?.player ?? null, third: third?.player ?? null }
      : null;
  }

  const lastRound = Math.max(...cut.map((match) => match.roundNumber));
  const winner = (match: TournamentMatch | undefined): TournamentPlayer | null =>
    match === undefined || match.winnerEntryId === null
      ? null
      : match.player1.entryId === match.winnerEntryId ? match.player1 : match.player2;
  const final = cut.find((match) => match.roundNumber === lastRound);
  const champion = winner(final);
  if (!final || !champion) return null;

  return {
    champion,
    runnerUp: final.player2 && champion === final.player1 ? final.player2 : final.player2 ? final.player1 : null,
    third: winner(snapshot.matches.find((match) => isStage(match, 'thirdplace'))),
  };
}

/** "Swiss Round 2", "Semifinals", "3rd place". */
export function matchStageName(snapshot: TournamentSnapshot, match: TournamentMatch): string {
  if (isStage(match, 'swiss')) return `Swiss Round ${match.roundNumber}`;
  if (isStage(match, 'thirdplace')) return '3rd place';
  return cutRoundName(match.roundNumber, cutRoundCount(snapshot)).title;
}
