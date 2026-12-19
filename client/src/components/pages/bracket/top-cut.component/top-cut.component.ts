import {
  ChangeDetectionStrategy,
  Component,
  computed,
  effect,
  inject,
  input,
  output,
  signal,
} from '@angular/core';
import { CommonModule, NgTemplateOutlet } from '@angular/common';
import { NgbTooltipModule } from '@ng-bootstrap/ng-bootstrap';
import {
  TournamentMatch,
  TournamentStanding,
} from '../../../../generated/socket-message';
import { TournamentService } from '../../../../services/tournament-service';
import {
  applyMatchResult,
  BracketMatch,
  BracketPlayer,
  BracketState,
  buildEmptyBracket,
  clampTopCutSize,
  cloneState,
  resetMatch,
  seedPlayersIntoBracket,
} from './bracket.util';
import { extractPlayers, initials } from './player.adapter';
import { PointButtonsComponent } from '../../../shared/point-buttons.component';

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
  imports: [CommonModule, NgTemplateOutlet, NgbTooltipModule, PointButtonsComponent],
  templateUrl: './top-cut.component.html',
  styleUrl: './top-cut.component.less',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class TopCutComponent {
  private readonly tournamentService = inject(TournamentService);

  readonly matches = input.required<TournamentMatch[]>();
  readonly standings = input<TournamentStanding[]>([]);
  readonly topCutSize = input<number>(0);
  readonly includeThirdPlaceMatch = input<boolean>(false);

  readonly matchResult = output<TopCutMatchResult>();
  readonly championChange = output<BracketPlayer | null>();

  readonly viewMode = signal<ViewMode>('bracket');
  readonly draftScores = signal<Record<string, { a: string; b: string }>>({});
  readonly selectedSideByMatch = signal<Record<string, 'A' | 'B' | null>>({});
  readonly errorByMatch = signal<Record<string, string>>({});

  readonly players = computed(() =>
    extractPlayers(this.matches() ?? [], this.standings() ?? [])
  );

  readonly size = computed(() =>
    clampTopCutSize(this.topCutSize() ?? 0, this.players().length)
  );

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

  constructor() {
    effect(() => {
      const players = this.seededPlayers();
      const size = this.size();
      const third = this.includeThirdPlaceMatch();
      const next = seedPlayersIntoBracket(buildEmptyBracket(size, third), players);
      this.state.set(next);
      this.draftScores.set({});
      this.selectedSideByMatch.set({});
      this.errorByMatch.set({});
    });
  }

  setView(mode: ViewMode): void {
    this.viewMode.set(mode);
  }

  onScoreInput(match: BracketMatch, side: 'a' | 'b', value: string): void {
    const cleaned = value === '' ? '' : String(Math.max(0, Math.floor(Number(value) || 0)));
    this.draftScores.update((all) => {
      const current = all[match.id] ?? {
        a: this.scoreText(match.slotA.score),
        b: this.scoreText(match.slotB.score),
      };
      const updated = { ...current, [side]: cleaned };

      const na = updated.a === '' ? null : Number(updated.a);
      const nb = updated.b === '' ? null : Number(updated.b);
      if (na !== null && nb !== null && na !== nb) {
        this.selectedSideByMatch.update((sides) => ({
          ...sides,
          [match.id]: na > nb ? 'A' : 'B',
        }));
      }

      return {
        ...all,
        [match.id]: updated,
      };
    });
    this.clearError(match.id);
  }

  addFinishPoints(match: BracketMatch, side: 'A' | 'B', points: 3 | 2 | 1): void {
    if (match.locked || !match.slotA.player || !match.slotB.player) {
      return;
    }

    const current = this.draftFor(match);
    const baseA = current.a === '' ? 0 : Math.max(0, Number(current.a) || 0);
    const baseB = current.b === '' ? 0 : Math.max(0, Number(current.b) || 0);

    const nextA = side === 'A' ? baseA + points : baseA;
    const nextB = side === 'B' ? baseB + points : baseB;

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
    }

    this.clearError(match.id);
  }

  resetDraftScores(match: BracketMatch): void {
    if (match.locked) {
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
    if (match.locked || !match.slotA.player || !match.slotB.player) {
      return false;
    }
    const { a, b } = this.draftFor(match);
    const chosenSide = this.selectedSideByMatch()[match.id] ?? null;
    if (a === '' || b === '') {
      return chosenSide !== null;
    }
    const na = Number(a);
    const nb = Number(b);
    return (
      Number.isFinite(na) &&
      Number.isFinite(nb) &&
      na >= 0 &&
      nb >= 0 &&
      (na !== nb || chosenSide !== null)
    );
  }

  confirm(match: BracketMatch): void {
    if (!this.canConfirm(match)) {
      const { a, b } = this.draftFor(match);
      let message = 'Enter scores or use +3 / +2 / +1 buttons, and pick a winner if tied.';
      if (a === '' || b === '') {
        message = 'Enter both scores or select a winner first.';
      }
      this.errorByMatch.update((e) => ({ ...e, [match.id]: message }));
      return;
    }

    const { a, b } = this.draftFor(match);
    const scoreA = a === '' ? 0 : Number(a);
    const scoreB = b === '' ? 0 : Number(b);
    const sideOverride =
      scoreA === scoreB ? (this.selectedSideByMatch()[match.id] ?? null) : null;

    const current = cloneState(this.state());
    const result = applyMatchResult(current, match.id, scoreA, scoreB, sideOverride);
    this.state.set(result.state);
    this.draftScores.update((all) => ({
      ...all,
      [match.id]: { a: String(scoreA), b: String(scoreB) },
    }));
    this.persistAndEmit(match, scoreA, scoreB, result.winner, result.state);
  }

  pickWinner(match: BracketMatch, side: 'A' | 'B'): void {
    if (match.locked || !match.slotA.player || !match.slotB.player) {
      return;
    }
    const draft = this.draftFor(match);
    let scoreA = draft.a === '' ? 0 : Math.max(0, Number(draft.a) || 0);
    let scoreB = draft.b === '' ? 0 : Math.max(0, Number(draft.b) || 0);

    if (scoreA === scoreB) {
      scoreA = side === 'A' ? 1 : 0;
      scoreB = side === 'B' ? 1 : 0;
    } else if ((side === 'A' && scoreA < scoreB) || (side === 'B' && scoreB < scoreA)) {
      const temp = scoreA;
      scoreA = scoreB;
      scoreB = temp;
    }

    this.selectedSideByMatch.update((sides) => ({ ...sides, [match.id]: side }));

    const current = cloneState(this.state());
    const result = applyMatchResult(current, match.id, scoreA, scoreB, side);
    this.state.set(result.state);
    this.draftScores.update((all) => ({
      ...all,
      [match.id]: { a: String(scoreA), b: String(scoreB) },
    }));
    this.clearError(match.id);

    this.persistAndEmit(match, scoreA, scoreB, result.winner, result.state);
  }

  private resolveBackendMatchId(match: BracketMatch): number | null {
    const p1Id = match.slotA.player?.entryId;
    const p2Id = match.slotB.player?.entryId;
    if (!p1Id || !p2Id) {
      return null;
    }

    const candidates = (this.matches() ?? []).filter(
      (m) => m.stage.toLowerCase() !== 'swiss'
    );
    const matched = candidates.find((m) => {
      const m1 = m.player1.entryId;
      const m2 = m.player2?.entryId;
      const samePair =
        (m1 === p1Id && m2 === p2Id) || (m1 === p2Id && m2 === p1Id);
      if (!samePair) {
        return false;
      }
      if (match.roundIndex >= 0 && m.roundNumber > 0) {
        return m.roundNumber === match.roundIndex + 1;
      }
      return true;
    });

    return matched?.id ?? null;
  }

  private persistAndEmit(
    match: BracketMatch,
    scoreA: number,
    scoreB: number,
    winner: BracketPlayer | null,
    nextState: BracketState,
  ): void {
    const tournamentId =
      this.tournamentService.currentTournament()?.tournament.id ??
      this.tournamentService.selectedTournamentId();

    const backendMatchId = this.resolveBackendMatchId(match);
    if (tournamentId && backendMatchId !== null) {
      this.tournamentService.saveMatchResult({
        tournamentId,
        matchId: backendMatchId,
        player1Points: scoreA,
        player2Points: scoreB,
        winnerEntryId: winner?.entryId ?? null,
      });
    }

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

    if (match.isFinal) {
      this.championChange.emit(nextState.champion);
    }
  }

  undo(match: BracketMatch): void {
    const current = cloneState(this.state());
    const destLocked = this.isDownstreamLocked(current, match);
    if (destLocked) {
      this.errorByMatch.update((e) => ({
        ...e,
        [match.id]: 'Reset later matches before undoing this one.',
      }));
      return;
    }
    this.state.set(resetMatch(current, match.id));
    this.draftScores.update((all) => {
      const copy = { ...all };
      delete copy[match.id];
      return copy;
    });
    this.selectedSideByMatch.update((sides) => {
      const copy = { ...sides };
      delete copy[match.id];
      return copy;
    });
    this.clearError(match.id);
    if (match.isFinal) {
      this.championChange.emit(null);
    }
  }

  canUndo(match: BracketMatch): boolean {
    return match.locked && !this.isDownstreamLocked(this.state(), match);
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

  private isDownstreamLocked(state: BracketState, match: BracketMatch): boolean {
    if (match.isThirdPlace || match.isFinal) {
      return false;
    }
    const nextRound = state.rounds[match.roundIndex + 1];
    const next = nextRound?.matches[Math.floor(match.matchIndex / 2)];
    return !!next?.locked;
  }
}