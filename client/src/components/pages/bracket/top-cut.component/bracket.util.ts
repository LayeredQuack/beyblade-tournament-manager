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
  score: number | null;
  isWinner: boolean;
  isLoser: boolean;
  isBye: boolean;
}

export interface BracketMatch {
  id: string;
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
    return 'Finals';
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
    score: null,
    isWinner: false,
    isLoser: false,
    isBye,
  };
}

function slotFromPlayer(player: BracketPlayer | null, isBye = false): BracketSlot {
  return {
    player,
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