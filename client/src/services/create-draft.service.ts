import { Service } from '@angular/core';

export interface RosterDraftPlayer {
  playerId: number;
  username: string;
  displayName: string;
  profilePictureUrl: string | null;
}

export interface CreateDraft {
  name: string;
  swissRounds: number;
  topCutSize: number;
  includeThirdPlaceMatch: boolean;
  stadiumCount: number;
  players: RosterDraftPlayer[];
}

const STORAGE_KEY = 'beyblade-tournament-manager.create-draft';

const EMPTY_DRAFT: CreateDraft = {
  name: 'Local Beyblade Tournament',
  swissRounds: 3,
  topCutSize: 8,
  includeThirdPlaceMatch: false,
  stadiumCount: 1,
  players: [],
};

/** Remembers a half-finished tournament setup across navigation and page reloads. */
@Service()
export class CreateDraftService {
  value: CreateDraft = this.load();

  save(draft: CreateDraft): void {
    this.value = draft;
    try {
      sessionStorage.setItem(STORAGE_KEY, JSON.stringify(draft));
    } catch {
      // Still remembered until the page is reloaded.
    }
  }

  clear(): void {
    this.save(EMPTY_DRAFT);
  }

  private load(): CreateDraft {
    try {
      const saved = JSON.parse(sessionStorage.getItem(STORAGE_KEY) ?? 'null') as Partial<CreateDraft> | null;
      if (saved && Array.isArray(saved.players)) return { ...EMPTY_DRAFT, ...saved };
    } catch {
      // Start from an empty setup.
    }
    return EMPTY_DRAFT;
  }
}
