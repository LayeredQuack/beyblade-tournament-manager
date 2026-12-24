import type { TournamentMatch } from '../../../../generated/socket-message';
export interface BracketPlayer {
  id: string;
  entryId: number;
  displayName: string;
  profilePicture: string | null;
  seed: number;
  rank: number;
  raw?: unknown;
}

export interface BracketSlot {
  player: BracketPlayer | null;
  beyblades: string;
  score: number | null;
  isWinner: boolean;
  isLoser: boolean;
  isBye: boolean;
}

export interface BracketMatch {
  id: string;
  backendMatchId: number | null;
  /** Entry IDs in the exact order expected by the server's match-result API. */
  backendPlayer1EntryId: number | null;
  backendPlayer2EntryId: number | null;
  roundIndex: number;
  matchIndex: number;
  label: string;
  slotA: BracketSlot;
  slotB: BracketSlot;
  isThirdPlace: boolean;
  isFinal: boolean;
  locked: boolean;
}

export interface BracketRound {
  name: string;
  roundIndex: number;
  matches: BracketMatch[];
}

export interface BracketState {
  size: number;
  rounds: BracketRound[];
  thirdPlace: BracketMatch | null;
  champion: BracketPlayer | null;
  thirdPlaceFinisher: BracketPlayer | null;
}

export function nextPowerOfTwo(n: number): number {
  if (n <= 1) {
    return 2;
  }
  return 2 ** Math.ceil(Math.log2(n));
}

export function clampTopCutSize(requested: number, playerCount: number): number {
  const count = Math.max(playerCount, 2);
  if (!requested || requested < 2) {
    return nextPowerOfTwo(count);
  }
  return nextPowerOfTwo(Math.min(requested, count));
}

export function seedPlacement(size: number): number[] {
  const n = nextPowerOfTwo(Math.max(size, 2));
  let seeds = [1];
  while (seeds.length < n) {
    const roundSize = seeds.length * 2;
    const next: number[] = [];
    for (const seed of seeds) {
      next.push(seed);
      next.push(roundSize + 1 - seed);
    }
    seeds = next;
  }
  return seeds;
}

export function roundName(roundIndex: number, totalRounds: number, matchCount: number): string {
  const remaining = totalRounds - roundIndex;
  if (remaining === 1) {
    return 'Grand Final';
  }
  if (remaining === 2) {
    return 'Semifinals';
  }
  if (remaining === 3) {
    return 'Quarterfinals';
  }
  return `Round of ${matchCount * 2}`;
}

function emptySlot(isBye = false): BracketSlot {
  return {
    player: null,
    beyblades: '',
    score: null,
    isWinner: false,
    isLoser: false,
    isBye,
  };
}

function slotFromPlayer(player: BracketPlayer | null, isBye = false): BracketSlot {
  return {
    player,
    beyblades: '',
    score: null,
    isWinner: false,
    isLoser: false,
    isBye,
  };
}

export function buildEmptyBracket(
  size: number,
  includeThirdPlace: boolean,
): BracketState {
  const n = nextPowerOfTwo(Math.max(size, 2));
  const totalRounds = Math.log2(n);
  const rounds: BracketRound[] = [];

  for (let r = 0; r < totalRounds; r++) {
    const matchCount = n / 2 ** (r + 1);
    const matches: BracketMatch[] = [];
    for (let m = 0; m < matchCount; m++) {
      matches.push({
        id: `r${r}-m${m}`,
        backendMatchId: null,
        backendPlayer1EntryId: null,
        backendPlayer2EntryId: null,
        roundIndex: r,
        matchIndex: m,
        label: `M${m + 1}`,
        slotA: emptySlot(),
        slotB: emptySlot(),
        isThirdPlace: false,
        isFinal: r === totalRounds - 1,
        locked: false,
      });
    }
    rounds.push({
      name: roundName(r, totalRounds, matchCount),
      roundIndex: r,
      matches,
    });
  }

  const thirdPlace: BracketMatch | null = includeThirdPlace && totalRounds >= 2
    ? {
        id: 'third-place',
        backendMatchId: null,
        backendPlayer1EntryId: null,
        backendPlayer2EntryId: null,
        roundIndex: -1,
        matchIndex: 0,
        label: '3rd Place',
        slotA: emptySlot(),
        slotB: emptySlot(),
        isThirdPlace: true,
        isFinal: false,
        locked: false,
      }
    : null;

  return { size: n, rounds, thirdPlace, champion: null, thirdPlaceFinisher: null };
}

export function seedPlayersIntoBracket(
  state: BracketState,
  players: BracketPlayer[],
): BracketState {
  const first = state.rounds[0];
  if (!first) {
    return state;
  }

  const placement = seedPlacement(state.size);
  const bySeed = new Map<number, BracketPlayer>();
  for (const p of players) {
    bySeed.set(p.seed, p);
  }

  first.matches.forEach((match, m) => {
    const seedA = placement[m * 2];
    const seedB = placement[m * 2 + 1];
    const playerA = bySeed.get(seedA) ?? null;
    const playerB = bySeed.get(seedB) ?? null;
    match.slotA = slotFromPlayer(playerA, !playerA && !!playerB);
    match.slotB = slotFromPlayer(playerB, !playerB && !!playerA);
    if (!playerA && !playerB) {
      match.slotA.isBye = true;
      match.slotB.isBye = true;
    }
  });

  return applyByes(state);
}

/**
 * Reconstructs the client bracket from authoritative server matches.
 * The opening round is hydrated by its persisted bracket slots first, preserving
 * the original bracket shape when a player drops and the server converts a match
 * into a bye. Completed results are then replayed in round order.
 */
export function hydrateBracketFromMatches(state: BracketState, matches: TournamentMatch[]): BracketState {
  const planned = [...(matches ?? [])]
    .filter((m) => m.stage.toLowerCase() !== 'swiss')
    .sort((a, b) => a.roundNumber - b.roundNumber || a.bracketSlot - b.bracketSlot || a.id - b.id);

  const firstRound = state.rounds[0];
  const openingMatches = planned.filter(
    (match) => match.stage.toLowerCase() === 'topcut' && match.roundNumber === 1,
  );

  if (firstRound && openingMatches.length > 0) {
    // Keep active player objects from the seed projection, but let persisted match
    // slots—not a fresh standings sort—decide their bracket positions.
    const playersByEntryId = new Map<number, BracketPlayer>();
    for (const match of firstRound.matches) {
      for (const slot of [match.slotA, match.slotB]) {
        if (slot.player) playersByEntryId.set(slot.player.entryId, slot.player);
      }
    }

    for (const match of firstRound.matches) {
      match.slotA = emptySlot();
      match.slotB = emptySlot();
      match.locked = false;
      match.backendMatchId = null;
      match.backendPlayer1EntryId = null;
      match.backendPlayer2EntryId = null;
    }
    for (const round of state.rounds.slice(1)) {
      for (const match of round.matches) {
        match.slotA = emptySlot();
        match.slotB = emptySlot();
        match.locked = false;
        match.backendMatchId = null;
        match.backendPlayer1EntryId = null;
        match.backendPlayer2EntryId = null;
      }
    }
    if (state.thirdPlace) {
      state.thirdPlace.slotA = emptySlot();
      state.thirdPlace.slotB = emptySlot();
      state.thirdPlace.locked = false;
      state.thirdPlace.backendMatchId = null;
      state.thirdPlace.backendPlayer1EntryId = null;
      state.thirdPlace.backendPlayer2EntryId = null;
    }
    state.champion = null;
    state.thirdPlaceFinisher = null;

    for (const backend of openingMatches) {
      const target = firstRound.matches[backend.bracketSlot - 1];
      if (!target) continue;
      target.slotA = slotFromPlayer(playersByEntryId.get(backend.player1.entryId) ?? null);
      target.slotB = slotFromPlayer(
        backend.player2 ? playersByEntryId.get(backend.player2.entryId) ?? null : null,
      );
      target.backendMatchId = backend.id;
      target.backendPlayer1EntryId = backend.player1.entryId;
      target.backendPlayer2EntryId = backend.player2?.entryId ?? null;
    }
  }

  for (const backend of planned) {
    const third = backend.stage.toLowerCase() === 'thirdplace';
    const target = third ? state.thirdPlace : state.rounds[backend.roundNumber - 1]?.matches[backend.bracketSlot - 1];
    if (!target) continue;

    target.slotA.beyblades = target.slotA.player?.entryId === backend.player1.entryId
      ? backend.player1Beyblades
      : backend.player2 !== null && target.slotA.player?.entryId === backend.player2.entryId
        ? backend.player2Beyblades
        : '';
    target.slotB.beyblades = target.slotB.player?.entryId === backend.player1.entryId
      ? backend.player1Beyblades
      : backend.player2 !== null && target.slotB.player?.entryId === backend.player2.entryId
        ? backend.player2Beyblades
        : '';

    if (backend.isBye || backend.player2 === null) {
      target.backendMatchId = backend.id;
      target.backendPlayer1EntryId = backend.player1.entryId;
      target.backendPlayer2EntryId = null;
      const recipient = target.slotA.player?.entryId === backend.player1.entryId ? target.slotA
        : target.slotB.player?.entryId === backend.player1.entryId ? target.slotB : null;
      if (recipient && backend.winnerEntryId === backend.player1.entryId) {
        const bye = recipient === target.slotA ? target.slotB : target.slotA;
        recipient.isWinner = true;
        recipient.isLoser = false;
        bye.isBye = true;
        bye.isLoser = true;
        target.locked = true;
        advanceWinner(state, target, recipient.player);
      } else if (backend.isCompleted && backend.winnerEntryId === null) {
        // A double-drop void has no advancing player and must not look editable.
        target.slotA = emptySlot(true);
        target.slotB = emptySlot(true);
        target.locked = true;
      }
      continue;
    }

    const samePair =
      (target.slotA.player?.entryId === backend.player1.entryId && target.slotB.player?.entryId === backend.player2.entryId) ||
      (target.slotA.player?.entryId === backend.player2.entryId && target.slotB.player?.entryId === backend.player1.entryId);
    if (!samePair) continue;
    target.backendMatchId = backend.id;
    target.backendPlayer1EntryId = backend.player1.entryId;
    target.backendPlayer2EntryId = backend.player2.entryId;
    if (!backend.isCompleted || backend.winnerEntryId === null) continue;

    const scoreA = target.slotA.player?.entryId === backend.player1.entryId ? backend.player1Points : backend.player2Points;
    const scoreB = target.slotB.player?.entryId === backend.player2.entryId ? backend.player2Points : backend.player1Points;
    const winnerSide = target.slotA.player?.entryId === backend.winnerEntryId ? 'A'
      : target.slotB.player?.entryId === backend.winnerEntryId ? 'B' : null;
    if (!winnerSide) continue;
    const result = applyMatchResult(state, target.id, scoreA, scoreB, winnerSide);
    if (result.match) result.match.backendMatchId = backend.id;
  }
  return state;
}

/** Converts visible slot scores into the persisted backend player1/player2 order. */
export function toBackendScoreOrder(
  match: BracketMatch,
  scoreA: number,
  scoreB: number,
): { player1Points: number; player2Points: number } {
  if (match.backendPlayer1EntryId === null || match.backendPlayer2EntryId === null) {
    throw new Error(`Bracket match ${match.id} is missing its persisted participant order.`);
  }

  if (
    match.slotA.player?.entryId === match.backendPlayer1EntryId &&
    match.slotB.player?.entryId === match.backendPlayer2EntryId
  ) {
    return { player1Points: scoreA, player2Points: scoreB };
  }
  if (
    match.slotA.player?.entryId === match.backendPlayer2EntryId &&
    match.slotB.player?.entryId === match.backendPlayer1EntryId
  ) {
    return { player1Points: scoreB, player2Points: scoreA };
  }

  // A stale/mismatched slot must not silently reverse a persisted result.
  throw new Error(`Bracket match ${match.id} no longer matches its persisted participants.`);
}

export function applyByes(state: BracketState): BracketState {
  const first = state.rounds[0];
  if (!first) {
    return state;
  }
  for (const match of first.matches) {
    const aBye = !match.slotA.player && match.slotB.player;
    const bBye = !match.slotB.player && match.slotA.player;
    if (aBye) {
      match.slotA.isBye = true;
      match.slotB.isWinner = true;
      match.slotB.isLoser = false;
      match.slotA.isLoser = true;
      match.locked = true;
      advanceWinner(state, match, match.slotB.player);
    } else if (bBye) {
      match.slotB.isBye = true;
      match.slotA.isWinner = true;
      match.slotA.isLoser = false;
      match.slotB.isLoser = true;
      match.locked = true;
      advanceWinner(state, match, match.slotA.player);
    }
  }
  return state;
}

function destinationFor(state: BracketState, match: BracketMatch): {
  next: BracketMatch;
  slot: 'A' | 'B';
} | null {
  if (match.isThirdPlace || match.isFinal) {
    return null;
  }
  const nextRound = state.rounds[match.roundIndex + 1];
  if (!nextRound) {
    return null;
  }
  const nextIndex = Math.floor(match.matchIndex / 2);
  const next = nextRound.matches[nextIndex];
  if (!next) {
    return null;
  }
  return {
    next,
    slot: match.matchIndex % 2 === 0 ? 'A' : 'B',
  };
}

function semifinalLosers(state: BracketState): Array<BracketPlayer | null> {
  const semis = state.rounds.length >= 2 ? state.rounds[state.rounds.length - 2] : null;
  if (!semis) {
    return [null, null];
  }
  return semis.matches.map((m) => {
    if (m.slotA.isLoser) {
      return m.slotA.player;
    }
    if (m.slotB.isLoser) {
      return m.slotB.player;
    }
    return null;
  });
}

export function advanceWinner(
  state: BracketState,
  match: BracketMatch,
  winner: BracketPlayer | null,
): BracketState {
  if (match.isThirdPlace) {
    state.thirdPlaceFinisher = winner;
    return state;
  }

  if (match.isFinal) {
    state.champion = winner;
    return state;
  }

  const dest = destinationFor(state, match);
  if (dest) {
    const slot = dest.slot === 'A' ? dest.next.slotA : dest.next.slotB;
    slot.player = winner;
    slot.score = null;
    slot.isWinner = false;
    slot.isLoser = false;
    slot.isBye = false;
  }

  if (state.thirdPlace && match.roundIndex === state.rounds.length - 2) {
    const losers = semifinalLosers(state);
    const bothReady = losers.every((p) => !!p);
    if (bothReady && !state.thirdPlace.locked) {
      state.thirdPlace.slotA.player = losers[0];
      state.thirdPlace.slotB.player = losers[1];
    }
  }

  return state;
}

export function applyMatchResult(
  state: BracketState,
  matchId: string,
  scoreA: number | null,
  scoreB: number | null,
  winnerSide: 'A' | 'B' | null,
): { state: BracketState; match: BracketMatch | null; winner: BracketPlayer | null } {
  const match =
    state.rounds.flatMap((r) => r.matches).find((m) => m.id === matchId) ??
    (state.thirdPlace?.id === matchId ? state.thirdPlace : null);

  if (!match || match.locked) {
    return { state, match: match ?? null, winner: null };
  }
  if (!match.slotA.player || !match.slotB.player) {
    return { state, match, winner: null };
  }

  let side = winnerSide;
  if (!side && scoreA != null && scoreB != null && scoreA !== scoreB) {
    side = scoreA > scoreB ? 'A' : 'B';
  }
  if (!side) {
    match.slotA.score = scoreA;
    match.slotB.score = scoreB;
    return { state, match, winner: null };
  }

  match.slotA.score = scoreA;
  match.slotB.score = scoreB;
  match.slotA.isWinner = side === 'A';
  match.slotB.isWinner = side === 'B';
  match.slotA.isLoser = side === 'B';
  match.slotB.isLoser = side === 'A';
  match.locked = true;

  const winner = side === 'A' ? match.slotA.player : match.slotB.player;
  advanceWinner(state, match, winner);
  return { state, match, winner };
}

export function resetMatch(state: BracketState, matchId: string): BracketState {
  const all: BracketMatch[] = [
    ...state.rounds.flatMap((r) => r.matches),
    ...(state.thirdPlace ? [state.thirdPlace] : []),
  ];
  const match = all.find((m) => m.id === matchId);
  if (!match) {
    return state;
  }

  const dest = destinationFor(state, match);
  if (dest?.next.locked) {
    return state;
  }

  match.locked = false;
  match.slotA.isWinner = false;
  match.slotB.isWinner = false;
  match.slotA.isLoser = false;
  match.slotB.isLoser = false;
  match.slotA.score = null;
  match.slotB.score = null;

  if (dest) {
    const slot = dest.slot === 'A' ? dest.next.slotA : dest.next.slotB;
    slot.player = null;
    slot.score = null;
    slot.isWinner = false;
    slot.isLoser = false;
  }

  if (match.isFinal) {
    state.champion = null;
  }
  if (match.isThirdPlace) {
    state.thirdPlaceFinisher = null;
  }

  if (state.thirdPlace && match.roundIndex === state.rounds.length - 2) {
    state.thirdPlace.slotA.player = null;
    state.thirdPlace.slotB.player = null;
    state.thirdPlace.slotA.score = null;
    state.thirdPlace.slotB.score = null;
    state.thirdPlace.locked = false;
    state.thirdPlace.slotA.isWinner = false;
    state.thirdPlace.slotB.isWinner = false;
    state.thirdPlaceFinisher = null;
  }

  return state;
}

export function cloneState(state: BracketState): BracketState {
  return structuredClone(state);
}