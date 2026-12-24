import { TournamentMatch } from '../generated/socket-message';
import { testMatch, testPlayer, testSnapshot } from '../testing/snapshot';
import { bladerStatus, playingNow, waitingMatches } from './match-queue';

const at = (match: TournamentMatch, stadium: number | null, queuePosition: number | null = null) =>
  ({ ...match, stadium, queuePosition });

describe('match queue', () => {
  const swiss = testSnapshot('Swiss', 1, [
    at(testMatch(1, 'Swiss', 1, 1, [1, 2]), 2),
    at(testMatch(2, 'Swiss', 1, 2, [3, 4]), 1),
    at(testMatch(3, 'Swiss', 1, 3, [5, 6]), null, 2),
    at(testMatch(4, 'Swiss', 1, 4, [7, 8]), null, 1),
    testMatch(5, 'Swiss', 1, 5, [9, null]),
    at(testMatch(6, 'Swiss', 1, 6, [10, 11], [4, 1]), 1),
  ]);

  it('lists stadiums and the queue in the order people need them', () => {
    expect(playingNow(swiss).map((match) => match.id)).toEqual([2, 1]);
    expect(waitingMatches(swiss).map((match) => match.id)).toEqual([4, 3]);
  });

  it('tells each blader what to do next', () => {
    expect(bladerStatus(swiss, 2)).toMatchObject({ kind: 'playing', stadium: 2 });
    expect(bladerStatus(swiss, 6)).toMatchObject({ kind: 'queued', position: 2 });
    expect(bladerStatus(swiss, 9)).toEqual({ kind: 'bye' });
    expect(bladerStatus(swiss, 10)).toEqual({ kind: 'waiting', openMatches: 4 });
  });

  it('sends an eliminated semifinalist to the 3rd-place match first', () => {
    const cut = {
      ...testSnapshot('TopCut', 2, [
        testMatch(1, 'TopCut', 1, 1, [1, 4], [4, 0]),
        testMatch(2, 'TopCut', 1, 2, [2, 3], [4, 0]),
        at(testMatch(3, 'TopCut', 2, 1, [1, 2]), null, 1),
        at(testMatch(4, 'ThirdPlace', 2, 1, [4, 3]), 1),
      ]),
      players: [testPlayer(1), testPlayer(2), ...[3, 4, 5].map((id) => ({ ...testPlayer(id), isEliminated: true })),
        { ...testPlayer(6), isEliminated: true, isDropped: true }],
    };

    expect(bladerStatus(cut, 4).kind).toBe('playing');
    expect(bladerStatus(cut, 1).kind).toBe('queued');
    expect(bladerStatus(cut, 5).kind).toBe('eliminated');
    expect(bladerStatus(cut, 6).kind).toBe('dropped');
    expect(bladerStatus({ ...cut, tournament: { ...cut.tournament, status: 'Completed' } }, 5).kind).toBe('finished');
  });
});
