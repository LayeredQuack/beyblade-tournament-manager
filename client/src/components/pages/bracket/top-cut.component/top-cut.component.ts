import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  computed,
  effect,
  inject,
  input,
  output,
  signal,
} from '@angular/core';
import { CommonModule, NgTemplateOutlet } from '@angular/common';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { NgbTooltipModule } from '@ng-bootstrap/ng-bootstrap';
import {
  TournamentMatch,
  TournamentStanding,
} from '../../../../generated/socket-message';
import { TournamentService } from '../../../../services/tournament-service';
import {
  BracketMatch,
  BracketPlayer,
  BracketState,
  buildEmptyBracket,
  clampTopCutSize,
  hydrateBracketFromMatches,
  nextPowerOfTwo,
  seedPlayersIntoBracket,
  toBackendScoreOrder,
} from './bracket.util';
import { extractPlayers, initials } from './player.adapter';
import { PointButtonsComponent } from '../../../shared/point-buttons.component';
import { PlayerBeybladesComponent } from '../../../shared/player-beyblades/player-beyblades.component';
import { addFinishPoints } from '../scoring.util';

export interface TopCutMatchResult {
  matchId: string;
  tournamentId: number | null;
  roundIndex: number;
  matchIndex: number;
  isThirdPlace: boolean;
  isFinal: boolean;
  player1: BracketPlayer | null;
  player2: BracketPlayer | null;
  player1Points: number;
  player2Points: number;
  winnerEntryId: number | null;
  winner: BracketPlayer | null;
}

type ViewMode = 'bracket' | 'table';

@Component({
  selector: 'app-top-cut',
  standalone: true,
  imports: [CommonModule, NgTemplateOutlet, NgbTooltipModule, PointButtonsComponent, PlayerBeybladesComponent],
  templateUrl: './top-cut.component.html',
  styleUrl: './top-cut.component.less',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class TopCutComponent {
  private readonly tournamentService = inject(TournamentService);
  private readonly destroyRef = inject(DestroyRef);
  private lastEmittedChampionId: number | null | undefined = undefined;

  readonly matches = input.required<TournamentMatch[]>();
  readonly standings = input<TournamentStanding[]>([]);
  readonly topCutSize = input<number>(0);
  readonly includeThirdPlaceMatch = input<boolean>(false);
  readonly readOnly = input<boolean>(false);

  readonly matchResult = output<TopCutMatchResult>();
  readonly championChange = output<BracketPlayer | null>();

  readonly viewMode = signal<ViewMode>('bracket');
  readonly draftScores = signal<Record<string, { a: string; b: string }>>({});
  readonly selectedSideByMatch = signal<Record<string, 'A' | 'B' | null>>({});
  readonly errorByMatch = signal<Record<string, string>>({});
  readonly pendingMatchIds = signal<Record<string, boolean>>({});

  readonly players = computed(() =>
    extractPlayers(this.matches() ?? [], this.standings() ?? [])
  );

  readonly size = computed(() => {
    const openingMatchCount = (this.matches() ?? []).filter(
      (match) => match.stage.toLowerCase() === 'topcut' && match.roundNumber === 1,
    ).length;
    // Persisted opening bracket slots preserve the original size after drops.
    if (openingMatchCount > 0) {
      return nextPowerOfTwo(openingMatchCount * 2);
    }
    return clampTopCutSize(this.topCutSize() ?? 0, this.players().length);
  });

  readonly seededPlayers = computed(() => this.players().slice(0, this.size()));

  readonly state = signal<BracketState>(buildEmptyBracket(2, false));

  readonly rounds = computed(() => this.state().rounds);
  readonly thirdPlace = computed(() => this.state().thirdPlace);
  readonly champion = computed(() => this.state().champion);
  readonly thirdPlaceFinisher = computed(() => this.state().thirdPlaceFinisher);
  readonly hasPlayers = computed(() => this.seededPlayers().length >= 2);
  readonly tableMatches = computed(() => {
    const s = this.state();
    const list = s.rounds.flatMap((r) =>
      r.matches.map((m) => ({ match: m, roundName: r.name }))
    );
    if (s.thirdPlace) {
      list.push({ match: s.thirdPlace, roundName: '3rd Place' });
    }
    return list;
  });

  readonly initials = initials;
  readonly tournamentId = computed(() =>
    this.matches()[0]?.tournamentId ?? this.tournamentService.selectedTournamentId() ?? 0
  );

  constructor() {
    effect(() => {
      const players = this.seededPlayers();
      const size = this.size();
      const third = this.includeThirdPlaceMatch();
      const next = seedPlayersIntoBracket(buildEmptyBracket(size, third), players);
      const hydrated = hydrateBracketFromMatches(next, this.matches() ?? []);
      this.state.set(hydrated);
      this.draftScores.set({});
      this.selectedSideByMatch.set({});
      this.errorByMatch.set({});
      this.pendingMatchIds.set({});

      const championId = hydrated.champion?.entryId ?? null;
      if (this.lastEmittedChampionId !== undefined && championId !== this.lastEmittedChampionId) {
        this.championChange.emit(hydrated.champion);
      }
      this.lastEmittedChampionId = championId;
    });

    this.tournamentService.errors$
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((message) => {
        const pending = Object.keys(this.pendingMatchIds());
        if (pending.length === 0) return;
        this.errorByMatch.update((errors) => {
          const next = { ...errors };
          for (const matchId of pending) next[matchId] = message;
          return next;
        });
        this.pendingMatchIds.set({});
      });
  }

  setView(mode: ViewMode): void {
    this.viewMode.set(mode);
  }

  onScoreInput(match: BracketMatch, side: 'a' | 'b', value: string): void {
    if (match.backendMatchId === null || match.locked || this.isPending(match)) return;
    const cleaned = value === '' ? '' : String(Math.max(0, Math.floor(Number(value) || 0)));
    this.draftScores.update((all) => {
      const current = all[match.id] ?? {
        a: this.scoreText(match.slotA.score),
        b: this.scoreText(match.slotB.score),
      };
      const updated = { ...current, [side]: cleaned };

      return {
        ...all,
        [match.id]: updated,
      };
    });

    const na = cleaned === '' ? null : Number(cleaned);
    const otherValue = side === 'a' ? this.draftFor(match).b : this.draftFor(match).a;
    const nb = otherValue === '' ? null : Number(otherValue);
    if (na !== null && nb !== null && na !== nb) {
      this.selectedSideByMatch.update((sides) => ({
        ...sides,
        [match.id]: na > nb ? (side === 'a' ? 'A' : 'B') : (side === 'a' ? 'B' : 'A'),
      }));
    } else {
      this.selectedSideByMatch.update((sides) => ({ ...sides, [match.id]: null }));
    }
    this.clearError(match.id);
  }

  addFinishPoints(match: BracketMatch, side: 'A' | 'B', points: 3 | 2 | 1): void {
    if (match.locked || match.backendMatchId === null || this.isPending(match) || !match.slotA.player || !match.slotB.player) {
      return;
    }

    const current = this.draftFor(match);
    const baseA = current.a === '' ? 0 : Math.max(0, Number(current.a) || 0);
    const baseB = current.b === '' ? 0 : Math.max(0, Number(current.b) || 0);

    const nextA = side === 'A' ? addFinishPoints(baseA, points) : baseA;
    const nextB = side === 'B' ? addFinishPoints(baseB, points) : baseB;

    this.draftScores.update((all) => ({
      ...all,
      [match.id]: {
        a: String(nextA),
        b: String(nextB),
      },
    }));

    if (nextA > nextB) {
      this.selectedSideByMatch.update((sides) => ({ ...sides, [match.id]: 'A' }));
    } else if (nextB > nextA) {
      this.selectedSideByMatch.update((sides) => ({ ...sides, [match.id]: 'B' }));
    } else {
      this.selectedSideByMatch.update((sides) => ({ ...sides, [match.id]: null }));
    }

    this.clearError(match.id);
  }

  resetDraftScores(match: BracketMatch): void {
    if (match.locked || match.backendMatchId === null || this.isPending(match)) {
      return;
    }
    this.draftScores.update((all) => ({
      ...all,
      [match.id]: { a: '0', b: '0' },
    }));
    this.selectedSideByMatch.update((sides) => ({
      ...sides,
      [match.id]: null,
    }));
    this.clearError(match.id);
  }

  isPending(match: BracketMatch): boolean {
    return this.pendingMatchIds()[match.id] === true;
  }

  scoreText(score: number | null): string {
    return score == null ? '' : String(score);
  }

  draftFor(match: BracketMatch): { a: string; b: string } {
    return (
      this.draftScores()[match.id] ?? {
        a: this.scoreText(match.slotA.score),
        b: this.scoreText(match.slotB.score),
      }
    );
  }

  selectedSide(match: BracketMatch): 'A' | 'B' | null {
    if (match.slotA.isWinner) {
      return 'A';
    }
    if (match.slotB.isWinner) {
      return 'B';
    }
    return this.selectedSideByMatch()[match.id] ?? null;
  }

  canConfirm(match: BracketMatch): boolean {
    if (match.locked || match.backendMatchId === null || this.isPending(match) || !match.slotA.player || !match.slotB.player) {
      return false;
    }
    const { a, b } = this.draftFor(match);
    if (a === '' || b === '') return false;
    const na = Number(a);
    const nb = Number(b);
    const selectedSide = this.selectedSideByMatch()[match.id];
    const hasTieWinner = selectedSide === 'A' || selectedSide === 'B';
    return (
      Number.isFinite(na) &&
      Number.isFinite(nb) &&
      na >= 0 &&
      nb >= 0 &&
      (na !== nb || hasTieWinner)
    );
  }

  confirm(match: BracketMatch): void {
    if (!this.canConfirm(match)) {
      const { a, b } = this.draftFor(match);
      let message = 'Enter both scores before advancing this match.';
      if (a !== '' && b !== '' && Number(a) === Number(b)) {
        message = 'Select a winner for the tied score before advancing.';
      }
      this.errorByMatch.update((e) => ({ ...e, [match.id]: message }));
      return;
    }

    const { a, b } = this.draftFor(match);
    const scoreA = a === '' ? 0 : Number(a);
    const scoreB = b === '' ? 0 : Number(b);
    const sideOverride =
      scoreA === scoreB ? (this.selectedSideByMatch()[match.id] ?? null) : null;

    const winner = sideOverride === 'A'
      ? match.slotA.player
      : sideOverride === 'B'
        ? match.slotB.player
        : scoreA > scoreB ? match.slotA.player : match.slotB.player;
    this.persistAndEmit(match, scoreA, scoreB, winner);
  }

  needsTieBreak(match: BracketMatch): boolean {
    const { a, b } = this.draftFor(match);
    return a !== '' && b !== '' && Number.isFinite(Number(a)) && Number.isFinite(Number(b)) && Number(a) === Number(b);
  }

  onTieWinnerChange(match: BracketMatch, side: string): void {
    if (match.locked || this.isPending(match) || !this.needsTieBreak(match)) return;
    const selected: 'A' | 'B' | null = side === 'A' || side === 'B' ? side : null;
    this.selectedSideByMatch.update((sides) => ({ ...sides, [match.id]: selected }));
    this.clearError(match.id);
  }

  private persistAndEmit(
    match: BracketMatch,
    scoreA: number,
    scoreB: number,
    winner: BracketPlayer | null,
  ): void {
    const tournamentId =
      this.tournamentService.currentTournament()?.tournament.id ??
      this.tournamentService.selectedTournamentId();

    const backendMatchId = match.backendMatchId;
    if (!tournamentId || backendMatchId === null) return;
    if (this.tournamentService.connectionStatus() !== 'connected') {
      this.errorByMatch.update((all) => ({
        ...all,
        [match.id]: 'Not connected to the tournament server. Reconnect before saving this result.',
      }));
      return;
    }

    let backendScores: { player1Points: number; player2Points: number };
    try {
      backendScores = toBackendScoreOrder(match, scoreA, scoreB);
    } catch (error) {
      this.errorByMatch.update((all) => ({
        ...all,
        [match.id]: error instanceof Error ? error.message : 'Match participants changed. Refresh the tournament.',
      }));
      return;
    }

    this.pendingMatchIds.update((all) => ({ ...all, [match.id]: true }));
    this.tournamentService.saveMatchResult({
      tournamentId,
      matchId: backendMatchId,
      player1Points: backendScores.player1Points,
      player2Points: backendScores.player2Points,
      winnerEntryId: winner?.entryId ?? null,
    });

    this.matchResult.emit({
      matchId: match.id,
      tournamentId,
      roundIndex: match.roundIndex,
      matchIndex: match.matchIndex,
      isThirdPlace: match.isThirdPlace,
      isFinal: match.isFinal,
      player1: match.slotA.player,
      player2: match.slotB.player,
      player1Points: scoreA,
      player2Points: scoreB,
      winnerEntryId: winner?.entryId ?? null,
      winner,
    });

  }


  imgError(event: Event): void {
    const img = event.target as HTMLImageElement;
    img.style.display = 'none';
    const fallback = img.nextElementSibling as HTMLElement | null;
    if (fallback) {
      fallback.classList.remove('d-none');
    }
  }

  trackMatch(_index: number, match: BracketMatch): string {
    return match.id;
  }

  private clearError(matchId: string): void {
    this.errorByMatch.update((e) => {
      const copy = { ...e };
      delete copy[matchId];
      return copy;
    });
  }

}
