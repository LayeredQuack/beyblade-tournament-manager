import { testMatch as match, testSnapshot as snapshot } from '../testing/snapshot';
import { championCelebration, detectCelebrations } from './celebrations';
import { podiumOf, tournamentStages } from './tournament-stage';

describe('celebrations', () => {
  const kinds = (...args: Parameters<typeof detectCelebrations>) => detectCelebrations(...args).map((c) => c.kind);

  const semis = [match(10, 'TopCut', 1, 1, [1, 4]), match(11, 'TopCut', 1, 2, [2, 3])];
  const semisDone = [match(10, 'TopCut', 1, 1, [1, 4], [5, 2]), match(11, 'TopCut', 1, 2, [2, 3], [1, 5])];
  const finals = [...semisDone, match(12, 'TopCut', 2, 1, [1, 3]), match(13, 'ThirdPlace', 2, 1, [4, 2])];

  it('stays quiet on first load, reload and when switching events', () => {
    const now = snapshot('TopCut', 2, finals);
    expect(kinds(null, now)).toEqual([]);
    expect(kinds(now, now)).toEqual([]);
    expect(kinds(snapshot('Swiss', 1, [], { id: 8 }), now)).toEqual([]);
  });

  it('celebrates a Swiss win, then announces the next round', () => {
    const before = snapshot('Swiss', 1, [match(1, 'Swiss', 1, 1, [1, 2])]);
    const after = snapshot('Swiss', 2, [match(1, 'Swiss', 1, 1, [1, 2], [3, 5]), match(2, 'Swiss', 2, 1, [1, 2])]);
    const [win, stage] = detectCelebrations(before, after);
    expect(win).toMatchObject({ kind: 'victory', player: { entryId: 2 }, subtitle: '5 – 3 over Player 1' });
    expect(stage).toMatchObject({ kind: 'stage', title: 'Swiss Round 2' });
  });

  it('names the round a knockout winner advances to', () => {
    const [win] = detectCelebrations(snapshot('TopCut', 1, semis), snapshot('TopCut', 1, [semisDone[0], semis[1]]));
    expect(win).toMatchObject({ kind: 'advance', title: 'Advances to the Grand Final', player: { entryId: 1 } });
  });

  it('announces the final with both finalists', () => {
    const result = detectCelebrations(snapshot('TopCut', 1, [semisDone[0], semis[1]]), snapshot('TopCut', 2, finals));
    expect(result.at(-1)).toMatchObject({ kind: 'stage', title: 'Grand Final', names: ['Player 1', 'Player 3'] });
  });

  it('does not celebrate byes or score-only corrections', () => {
    const before = snapshot('TopCut', 1, [semisDone[0], semis[1]]);
    expect(kinds(before, snapshot('TopCut', 1, [match(10, 'TopCut', 1, 1, [1, 4], [6, 2]), semis[1]]))).toEqual([]);
    expect(kinds(snapshot('Swiss', 1, []), snapshot('Swiss', 1, [match(1, 'Swiss', 1, 1, [1, null])]))).toEqual([]);
  });

  it('crowns the champion once, with the full podium', () => {
    const done = snapshot('Completed', 2, [
      ...semisDone, match(12, 'TopCut', 2, 1, [1, 3], [2, 7]), match(13, 'ThirdPlace', 2, 1, [4, 2], [4, 1]),
    ]);
    expect(kinds(snapshot('TopCut', 2, finals), done)).toEqual(['champion']);
    expect(kinds(done, done)).toEqual([]);
    // Undoing the final puts it back on the bracket without any fanfare.
    expect(kinds(done, snapshot('TopCut', 2, finals))).toEqual([]);
    expect(podiumOf(done)).toMatchObject({ champion: { entryId: 3 }, runnerUp: { entryId: 1 }, third: { entryId: 4 } });
    expect(championCelebration(snapshot('TopCut', 2, finals))).toBeNull();
  });

  it('lists every stage of a three-round, top-eight event', () => {
    const event = snapshot('Swiss', 2, [], { topCutSize: 8 });
    expect(tournamentStages(event).map((s) => `${s.short}:${s.state}`)).toEqual([
      'R1:done', 'R2:current', 'R3:upcoming', 'Quarters:upcoming', 'Semis:upcoming', 'Final:upcoming',
    ]);
  });
});
