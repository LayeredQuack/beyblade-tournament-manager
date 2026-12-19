import { TournamentMatch, TournamentStanding } from '../../../../generated/socket-message';
import { BracketPlayer } from './bracket.util';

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

  return Array.from(seen.values())
    .sort((a, b) => a.rank - b.rank || a.displayName.localeCompare(b.displayName))
    .map((p, idx) => ({ ...p, seed: idx + 1 }));
}

export function initials(name: string): string {
  const parts = (name ?? '').trim().split(/\s+/).filter(Boolean);
  if (parts.length === 0) {
    return '?';
  }
  if (parts.length === 1) {
    return parts[0].slice(0, 2).toUpperCase();
  }
  return (parts[0][0] + parts[parts.length - 1][0]).toUpperCase();
}