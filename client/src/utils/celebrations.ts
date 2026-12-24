import type { TournamentMatch, TournamentPlayer, TournamentSnapshot } from '../generated/socket-message';
import { Podium, podiumOf, TournamentStage, tournamentStages } from './tournament-stage';

export type Celebration =
  | { kind: 'start'; title: string; kanji: string; subtitle: string }
  | { kind: 'stage'; stage: TournamentStage; title: string; kanji: string; subtitle: string; names: string[] }
  | { kind: 'victory'; player: TournamentPlayer; title: string; kanji: string; subtitle: string }
  | { kind: 'advance'; player: TournamentPlayer; title: string; kanji: string; subtitle: string }
  | { kind: 'champion'; tournamentName: string; podium: Podium; wins: number; losses: number };

export const nameOf = (player: TournamentPlayer) => player.displayName || player.username;

const currentIndex = (stages: TournamentStage[]) => stages.findIndex((stage) => stage.state === 'current');

export function championCelebration(snapshot: TournamentSnapshot): Celebration | null {
  const podium = podiumOf(snapshot);
  if (!podium) return null;
  const record = snapshot.standings.find((row) => row.player.entryId === podium.champion.entryId);
  return {
    kind: 'champion',
    tournamentName: snapshot.tournament.name,
    podium,
    wins: record?.wins ?? 0,
    losses: record?.losses ?? 0,
  };
}

/**
 * Works out what just happened by comparing two snapshots of the same tournament, so every
 * connected screen celebrates the same moments, whoever entered the result. Opening the
 * page or switching tournaments never celebrates old news.
 */
export function detectCelebrations(
  previous: TournamentSnapshot | null,
  next: TournamentSnapshot | null,
): Celebration[] {
  if (!previous || !next || previous.tournament.id !== next.tournament.id) return [];

  const crown = championCelebration(next);
  const oldChampion = podiumOf(previous)?.champion.entryId ?? null;
  if (crown?.kind === 'champion' && crown.podium.champion.entryId !== oldChampion) return [crown];

  // The final was taken back: the event is running again, which is nothing to cheer about.
  if (previous.tournament.status === 'Completed') return [];

  const celebrations: Celebration[] = [];
  const stages = tournamentStages(next);
  const before = new Map(previous.matches.map((match) => [match.id, match]));
  const decided = next.matches.filter((match) => {
    const old = before.get(match.id);
    return old && match.player2 && match.isCompleted && match.winnerEntryId !== null &&
      old.winnerEntryId !== match.winnerEntryId;
  });

  // After a reconnect several results can arrive at once; one hero moment is enough.
  const latest = decided.at(-1);
  if (latest) celebrations.push(victory(latest, stages));

  const now = currentIndex(stages);
  if (now > currentIndex(tournamentStages(previous))) {
    const stage = stages[now];
    const names = next.matches
      .filter((match) => match.roundNumber === next.tournament.currentRound &&
        (stage.kind === 'swiss' ? match.stage === 'Swiss' : match.stage === 'TopCut'))
      .flatMap((match) => [match.player1, match.player2])
      .filter((player): player is TournamentPlayer => player !== null)
      .map(nameOf);
    const entersCut = stage.kind !== 'swiss' && previous.tournament.status === 'Swiss';
    celebrations.push({
      kind: 'stage',
      stage,
      title: stage.title,
      kanji: stage.kanji,
      subtitle: entersCut
        ? `The top ${names.length} are decided`
        : stage.kind === 'final' ? 'One battle for the title' : `${stage.total} battles to come`,
      names: stage.kind === 'swiss' ? [] : names,
    });
  }

  return celebrations;
}

function victory(match: TournamentMatch, stages: TournamentStage[]): Celebration {
  const firstWon = match.winnerEntryId === match.player1.entryId;
  const player = firstWon ? match.player1 : match.player2!;
  const loser = firstWon ? match.player2! : match.player1;
  const [high, low] = firstWon
    ? [match.player1Points, match.player2Points]
    : [match.player2Points, match.player1Points];
  const result = `${high ?? 0} – ${low ?? 0} over ${nameOf(loser)}`;

  if (match.stage === 'ThirdPlace') {
    return { kind: 'advance', player, title: 'Takes third place', kanji: '第三位', subtitle: result };
  }
  if (match.stage === 'TopCut') {
    const index = stages.findIndex((stage) => stage.key === `cut-${match.roundNumber}`);
    const destination = stages[index + 1];
    if (destination) {
      return {
        kind: 'advance',
        player,
        title: `Advances to the ${destination.title}`,
        kanji: '勝ち上がり',
        subtitle: result,
      };
    }
  }
  return { kind: 'victory', player, title: 'Wins the battle', kanji: '勝利', subtitle: result };
}
