import { SaveMatchResultInput, TournamentService } from '../../../services/tournament-service';
import { CommandResult } from '../../../services/socket-command.service';
import { testMatch } from '../../../testing/snapshot';
import { ScoreEntry } from './score-entry';

describe('ScoreEntry', () => {
  let saved: SaveMatchResultInput[];
  let answer: (result: CommandResult) => void;

  const service = {
    saveMatchResult: (input: SaveMatchResultInput) => {
      saved.push(input);
      return new Promise<CommandResult>((resolve) => (answer = resolve));
    },
  } as unknown as TournamentService;
  const finished = {
    ...testMatch(42, 'Swiss', 1, 1, [1, 2], [8, 5]),
    player1ThreePointFinishes: 2, player1TwoPointFinishes: 1, player2ThreePointFinishes: 1, player2TwoPointFinishes: 1,
  };

  beforeEach(() => (saved = []));

  it('starts from the saved result and keeps what is not changed', () => {
    const entry = new ScoreEntry(service, finished);
    expect([entry.points(1), entry.points(2), entry.leader()]).toEqual([8, 5, 1]);
    void entry.save();
    expect(saved).toEqual([{
      tournamentId: 7, matchId: 42, player1Points: 8, player2Points: 5,
      player1ThreePointFinishes: 2, player1TwoPointFinishes: 1, player1OnePointFinishes: 0,
      player2ThreePointFinishes: 1, player2TwoPointFinishes: 1, player2OnePointFinishes: 0,
    }]);
  });

  it('drops finishes that no longer explain a typed score', () => {
    const entry = new ScoreEntry(service, finished);
    entry.type(1, '9');
    void entry.save();
    expect(saved[0]).toEqual(expect.objectContaining({
      player1Points: 9, player1ThreePointFinishes: 0, player1TwoPointFinishes: 0, player2ThreePointFinishes: 1,
    }));
  });

  it('refuses a tie', async () => {
    const entry = new ScoreEntry(service, finished);
    entry.type(1, '5');
    expect(entry.leader()).toBeNull();
    expect(await entry.save()).toBe(false);
    expect(entry.error()).toContain('tied');
    expect(saved).toEqual([]);
  });

  it('is locked while saving, then keeps the score for another try when it fails', async () => {
    const entry = new ScoreEntry(service, finished);
    const first = entry.save();
    entry.addFinish(2, 3);
    entry.reset(1);
    expect(await entry.save()).toBe(false);
    expect([entry.saving(), entry.points(1), entry.points(2), saved.length]).toEqual([true, 8, 5, 1]);

    answer({ ok: false, message: 'Too late.' });
    expect(await first).toBe(false);
    expect([entry.saving(), entry.error(), entry.points(1)]).toEqual([false, 'Too late.', 8]);

    const second = entry.save();
    expect(entry.error()).toBeNull();
    answer({ ok: true });
    expect(await second).toBe(true);
  });
});
