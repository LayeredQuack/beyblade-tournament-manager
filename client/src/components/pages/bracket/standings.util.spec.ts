import { TournamentStanding } from '../../../generated/socket-message';
import { compareTournamentStandings, sortTournamentStandings } from './standings.util';

function standing(entryId: number, wins: number, seed: number, overrides: Partial<TournamentStanding> = {}): TournamentStanding {
  return {
    rank: seed,
    player: {
      entryId,
      playerId: entryId,
      username: `p${entryId}`,
      displayName: `Player ${entryId}`,
      profilePictureUrl: null,
      seed,
      isEliminated: false,
      isDropped: false, externalUsername: null, platform: null, combo: null,
    },
    wins,
    losses: 0,
    byes: 0,
    pointsGiven: 0,
    pointsReceived: 0,
    pointDifferential: 0,
    threePointFinishes: 0,
    twoPointFinishes: 0,
    onePointFinishes: 0,
    ...overrides,
  };
}

describe('tournament standings ordering', () => {
  it('sorts by wins and then finish tie-breakers', () => {
    const entries = [
      standing(2, 2, 2),
      standing(1, 3, 1),
      standing(3, 2, 3, { threePointFinishes: 1 }),
    ];
    expect(sortTournamentStandings(entries).map((x) => x.player.entryId)).toEqual([1, 3, 2]);
  });

  it('places dropped and eliminated players after active players', () => {
    const active = standing(1, 0, 1);
    const eliminated = standing(2, 9, 2, {
      player: { ...standing(2, 9, 2).player, isEliminated: true },
    });
    const dropped = standing(3, 10, 3, {
      player: { ...standing(3, 10, 3).player, isDropped: true },
    });
    expect(sortTournamentStandings([dropped, eliminated, active]).map((x) => x.player.entryId)).toEqual([1, 2, 3]);
  });

  it('does not mutate the supplied array', () => {
    const entries = [standing(2, 0, 2), standing(1, 1, 1)];
    const original = [...entries];
    sortTournamentStandings(entries);
    expect(entries).toEqual(original);
    expect(compareTournamentStandings(entries[1], entries[0])).toBeLessThan(0);
  });
});
