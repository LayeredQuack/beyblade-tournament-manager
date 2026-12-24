import { TournamentMatch, TournamentPlayer } from '../../../../generated/socket-message';
import { buildEmptyBracket, clampTopCutSize, hydrateBracketFromMatches, seedPlayersIntoBracket, BracketPlayer, playerNumber } from './bracket.util';

function player(entryId: number): TournamentPlayer {
  return { entryId, playerId: entryId, username: `p${entryId}`, displayName: `Player ${entryId}`, profilePictureUrl: null, seed: entryId, isEliminated: false, isDropped: false, externalUsername: null, platform: null, combo: null, };
}

function bracketPlayer(entryId: number): BracketPlayer {
  return { id: String(entryId), entryId, displayName: `Player ${entryId}`, profilePicture: null, seed: entryId, rank: entryId };
}

function match(
  id: number, roundNumber: number, bracketSlot: number, p1: number, p2: number | null,
  winner: number | null, p1Points: number | null, p2Points: number | null,
  p1Beyblades = '', p2Beyblades = '',
): TournamentMatch {
  return {
    id, tournamentId: 1, stage: 'TopCut', roundNumber, bracketSlot,
    player1: player(p1), player2: p2 === null ? null : player(p2), winnerEntryId: winner,
    player1Points: p1Points, player2Points: p2Points, isBye: p2 === null,
    isCompleted: winner !== null, completedAt: winner === null ? null : '2026-01-01T00:00:00Z',
    player1ThreePointFinishes: 0, player1TwoPointFinishes: 0, player1OnePointFinishes: 0,
    player2ThreePointFinishes: 0, player2TwoPointFinishes: 0, player2OnePointFinishes: 0,
    player1Beyblades: p1Beyblades, player2Beyblades: p2Beyblades,
    stadium: null, queuePosition: null,
  };
}

describe('hydrateBracketFromMatches', () => {
  it('restores completed rounds, winner advancement, backend ids, and champion', () => {
    const initial = seedPlayersIntoBracket(buildEmptyBracket(4, false), [1, 2, 3, 4].map(bracketPlayer));
    const hydrated = hydrateBracketFromMatches(initial, [
      match(101, 1, 1, 1, 4, 1, 3, 1),
      match(102, 1, 2, 2, 3, 2, 3, 0),
      match(103, 2, 1, 1, 2, 1, 3, 2),
    ]);

    expect(hydrated.rounds[0].matches[0].backendMatchId).toBe(101);
    expect(hydrated.rounds[0].matches[0].locked).toBe(true);
    expect(hydrated.rounds[1].matches[0].slotA.player?.entryId).toBe(1);
    expect(hydrated.rounds[1].matches[0].slotB.player?.entryId).toBe(2);
    expect(hydrated.rounds[1].matches[0].backendMatchId).toBe(103);
    expect(hydrated.champion?.entryId).toBe(1);
  });

  it('attaches the persisted id to a server-created bye', () => {
    const initial = seedPlayersIntoBracket(buildEmptyBracket(4, false), [1, 2, 3].map(bracketPlayer));
    const hydrated = hydrateBracketFromMatches(initial, [
      match(201, 1, 1, 1, null, 1, null, null),
      match(202, 1, 2, 2, 3, null, null, null),
    ]);
    expect(hydrated.rounds[0].matches[0].backendMatchId).toBe(201);
    expect(hydrated.rounds[0].matches[0].locked).toBe(true);
    expect(hydrated.rounds[0].matches[1].backendMatchId).toBe(202);
  });


  it('preserves persisted bracket slots after a dropped player becomes a bye', () => {
    const initial = seedPlayersIntoBracket(buildEmptyBracket(4, false), [1, 2, 3, 4].map(bracketPlayer));
    const hydrated = hydrateBracketFromMatches(initial, [
      match(401, 1, 1, 1, null, 1, null, null),
      match(402, 1, 2, 2, 3, null, null, null),
    ]);

    expect(hydrated.rounds[0].matches[0].slotA.player?.entryId).toBe(1);
    expect(hydrated.rounds[0].matches[0].slotB.player).toBeNull();
    expect(hydrated.rounds[0].matches[1].slotA.player?.entryId).toBe(2);
    expect(hydrated.rounds[0].matches[1].slotB.player?.entryId).toBe(3);
    expect(hydrated.rounds[0].matches[1].backendMatchId).toBe(402);
  });


  it('knows which server player is shown on each side', () => {
    const initial = seedPlayersIntoBracket(buildEmptyBracket(4, false), [1, 2, 3, 4].map(bracketPlayer));
    const hydrated = hydrateBracketFromMatches(initial, [
      match(501, 1, 1, 1, 4, 1, 7, 2),
      match(502, 1, 2, 2, 3, 2, 5, 1),
      // The backend stores player 2 first, while the visible bracket has player 1 in slot A.
      match(503, 2, 1, 2, 1, null, null, null, 'Wizard Rod 1-60 Hexa', 'Dran Sword 1-80 Rush'),
    ]);
    const final = hydrated.rounds[1].matches[0];

    expect(final.slotA.player?.entryId).toBe(1);
    expect(final.slotB.player?.entryId).toBe(2);
    expect(final.backendPlayer1EntryId).toBe(2);
    expect(final.backendPlayer2EntryId).toBe(1);
    // The visible slot order is reversed from the backend order, so combo text must
    // follow the entry ID rather than simply copying player1/player2 into A/B.
    expect(final.slotA.beyblades).toBe('Dran Sword 1-80 Rush');
    expect(final.slotB.beyblades).toBe('Wizard Rod 1-60 Hexa');
    expect([playerNumber(final, 'A'), playerNumber(final, 'B')]).toEqual([2, 1]);
  });

  it('does not match a side to a player who is not in the persisted match', () => {
    const initial = seedPlayersIntoBracket(buildEmptyBracket(4, false), [1, 2, 3, 4].map(bracketPlayer));
    const hydrated = hydrateBracketFromMatches(initial, [
      match(701, 1, 1, 1, 4, null, null, null),
      match(702, 1, 2, 2, 3, null, null, null),
    ]);
    const first = hydrated.rounds[0].matches[0];
    first.slotA.player = bracketPlayer(3);

    expect([playerNumber(first, 'A'), playerNumber(first, 'B')]).toEqual([null, 2]);
  });

  it('clamps the configured cut size to the eligible entrant count before a bracket exists', () => {
    expect(clampTopCutSize(8, 5)).toBe(8);
    expect(clampTopCutSize(8, 2)).toBe(2);
    expect(clampTopCutSize(6, 5)).toBe(8);
  });

  it('does not assign a backend id when server participants do not match the bracket slot', () => {
    const initial = seedPlayersIntoBracket(buildEmptyBracket(4, false), [1, 2, 3, 4].map(bracketPlayer));
    const hydrated = hydrateBracketFromMatches(initial, [
      match(301, 1, 1, 1, 4, 1, 3, 1),
      match(302, 1, 2, 2, 3, 2, 3, 1),
      match(303, 2, 1, 4, 2, null, null, null),
    ]);
    expect(hydrated.rounds[1].matches[0].backendMatchId).toBeNull();
  });
});
