import { TournamentMatchItem } from '../../../../model/tournament-detail.model';
import { TournamentStandingEntry } from '../../../../model/tournament-detail.model';
import { BracketPlayer } from './bracket.util';

export function toBracketPlayerFromStanding(
  entry: TournamentStandingEntry,
  seed: number
): BracketPlayer {
  return {
    id: String(entry.entryId),
    entryId: entry.entryId,
    displayName: entry.displayName || entry.username,
    profilePicture: null,
    seed,
    rank: seed,
    raw: entry,
  };
}

export function extractPlayers(
  matches: TournamentMatchItem[],
  standings: TournamentStandingEntry[] = []
): BracketPlayer[] {
  const standingByEntryId = new Map<number, TournamentStandingEntry>();
  for (const s of standings) {
    standingByEntryId.set(s.entryId, s);
  }

  const seen = new Map<number, BracketPlayer>();

  for (const match of matches ?? []) {
    const candidates: Array<{ entryId: number | null; name: string }> = [
      { entryId: match.player1EntryId, name: match.player1Name },
    ];
    if (match.player2EntryId !== null) {
      candidates.push({ entryId: match.player2EntryId, name: match.player2Name });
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
        displayName: standing?.displayName || standing?.username || item.name || `Blader ${nextSeed}`,
        profilePicture: null,
        seed: standing?.seed ?? nextSeed,
        rank: standing?.seed ?? nextSeed,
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