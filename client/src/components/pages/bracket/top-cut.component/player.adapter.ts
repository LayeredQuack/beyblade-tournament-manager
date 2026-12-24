import { TournamentMatch, TournamentStanding } from '../../../../generated/socket-message';
import { BracketPlayer, nextPowerOfTwo, seedPlacement } from './bracket.util';

export function toBracketPlayerFromStanding(
  entry: TournamentStanding,
  seed: number
): BracketPlayer {
  return {
    id: String(entry.player.entryId),
    entryId: entry.player.entryId,
    displayName: entry.player.displayName || entry.player.username,
    profilePicture: entry.player.profilePictureUrl ?? null,
    seed,
    rank: seed,
    raw: entry,
  };
}

export function extractPlayers(
  matches: TournamentMatch[],
  standings: TournamentStanding[] = []
): BracketPlayer[] {
  const standingByEntryId = new Map<number, TournamentStanding>();
  for (const s of standings) {
    standingByEntryId.set(s.player.entryId, s);
  }

  const seen = new Map<number, BracketPlayer>();
  const allMatches = matches ?? [];
  const bracketMatches = allMatches.filter((match) => match.stage.toLowerCase() !== 'swiss');
  const sourceMatches = bracketMatches.length > 0 ? bracketMatches : allMatches;

  for (const match of sourceMatches) {
    const candidates: Array<{
      entryId: number | null;
      name: string;
      profilePictureUrl: string | null;
    }> = [
      {
        entryId: match.player1.entryId,
        name: match.player1.displayName || match.player1.username,
        profilePictureUrl: match.player1.profilePictureUrl ?? null,
      },
    ];

    if (match.player2 !== null) {
      candidates.push({
        entryId: match.player2.entryId,
        name: match.player2.displayName || match.player2.username,
        profilePictureUrl: match.player2.profilePictureUrl ?? null,
      });
    }

    for (const item of candidates) {
      if (!item.entryId || seen.has(item.entryId)) {
        continue;
      }
      const standing = standingByEntryId.get(item.entryId);
      const nextSeed = seen.size + 1;
      seen.set(item.entryId, {
        id: String(item.entryId),
        entryId: item.entryId,
        displayName:
          standing?.player.displayName ||
          standing?.player.username ||
          item.name ||
          `Blader ${nextSeed}`,
        profilePicture:
          standing?.player.profilePictureUrl ?? item.profilePictureUrl ?? null,
        seed: standing?.player.seed ?? nextSeed,
        rank: standing?.rank ?? standing?.player.seed ?? nextSeed,
        raw: standing ?? match,
      });
    }
  }

  // Seeds are fixed by the opening bracket. Live standings re-rank as players are knocked
  // out, so numbering by them would relabel everyone's seed mid-bracket.
  const opening = bracketMatches.filter(
    (match) => match.stage.toLowerCase() === 'topcut' && match.roundNumber === 1,
  );
  if (opening.length > 0) {
    const placement = seedPlacement(nextPowerOfTwo(Math.max(...opening.map((match) => match.bracketSlot)) * 2));
    const seeds = new Map<number, number>();
    for (const match of opening) {
      seeds.set(match.player1.entryId, placement[(match.bracketSlot - 1) * 2]);
      if (match.player2) seeds.set(match.player2.entryId, placement[(match.bracketSlot - 1) * 2 + 1]);
    }
    return Array.from(seen.values())
      .map((player) => ({ ...player, seed: seeds.get(player.entryId) ?? player.seed }))
      .sort((a, b) => a.seed - b.seed);
  }

  return Array.from(seen.values())
    .sort((a, b) => a.rank - b.rank || a.displayName.localeCompare(b.displayName))
    .map((p, idx) => ({ ...p, seed: idx + 1 }));
}
