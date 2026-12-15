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
  TournamentMatchItem,
  TournamentStandingEntry,
} from '../../../../model/tournament-detail.model';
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
  imports: [CommonModule, NgTemplateOutlet, NgbTooltipModule],
  templateUrl: './top-cut.component.html',
  styleUrl: './top-cut.component.less',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class TopCutComponent {
  private readonly tournamentService = inject(TournamentService);

  readonly matches = input.required<TournamentMatchItem[]>();
  readonly standings = input<TournamentStandingEntry[]>([]);
  readonly topCutSize = input<number>(0);
  readonly includeThirdPlaceMatch = input<boolean>(false);

  readonly matchResult = output<TopCutMatchResult>();
  readonly championChange = output<BracketPlayer | null>();

  readonly viewMode = signal<ViewMode>('bracket');
  readonly draftScores = signal<Record<string, { a: string; b: string }>>({});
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
      this.errorByMatch.set({});
    });
  }

  setView(mode: ViewMode): void {
    this.viewMode.set(mode);
  }

  onScoreInput(match: BracketMatch, side: 'a' | 'b', value: string): void {
    this.draftScores.update((all) => {
      const current = all[match.id] ?? {
        a: this.scoreText(match.slotA.score),
        b: this.scoreText(match.slotB.score),
      };
      return {
        ...all,
        [match.id]: { ...current, [side]: value },
      };
    });
    this.errorByMatch.update((e) => {
      const copy = { ...e };
      delete copy[match.id];
      return copy;
    });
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

  canConfirm(match: BracketMatch): boolean {
    if (match.locked || !match.slotA.player || !match.slotB.player) {
      return false;
    }
    const { a, b } = this.draftFor(match);
    if (a === '' || b === '') {
      return false;
    }
    const na = Number(a);
    const nb = Number(b);
    return Number.isFinite(na) && Number.isFinite(nb) && na !== nb && na >= 0 && nb >= 0;
  }

  confirm(match: BracketMatch): void {
    if (!this.canConfirm(match)) {
      const { a, b } = this.draftFor(match);
      let message = 'Enter both scores.';
      if (a !== '' && b !== '' && a === b) {
        message = 'Scores cannot be tied — enter a winner.';
      }
      this.errorByMatch.update((e) => ({ ...e, [match.id]: message }));
      return;
    }

    const { a, b } = this.draftFor(match);
    const scoreA = Number(a);
    const scoreB = Number(b);
    const current = cloneState(this.state());
    const result = applyMatchResult(current, match.id, scoreA, scoreB, null);
    this.state.set(result.state);
    this.persistAndEmit(match, scoreA, scoreB, result.winner, result.state);
  }

  pickWinner(match: BracketMatch, side: 'A' | 'B'): void {
    if (match.locked || !match.slotA.player || !match.slotB.player) {
      return;
    }
    const draft = this.draftFor(match);
    let scoreA = draft.a === '' ? null : Number(draft.a);
    let scoreB = draft.b === '' ? null : Number(draft.b);

    if (scoreA == null || scoreB == null || scoreA === scoreB) {
      scoreA = side === 'A' ? 1 : 0;
      scoreB = side === 'B' ? 1 : 0;
    } else if ((side === 'A' && scoreA < scoreB) || (side === 'B' && scoreB < scoreA)) {
      scoreA = side === 'A' ? 1 : 0;
      scoreB = side === 'B' ? 1 : 0;
    }

    const current = cloneState(this.state());
    const result = applyMatchResult(current, match.id, scoreA, scoreB, side);
    this.state.set(result.state);
    this.draftScores.update((all) => ({
      ...all,
      [match.id]: { a: String(scoreA), b: String(scoreB) },
    }));

    this.persistAndEmit(match, scoreA, scoreB, result.winner, result.state);
  }

  private persistAndEmit(
    match: BracketMatch,
    scoreA: number,
    scoreB: number,
    winner: BracketPlayer | null,
    nextState: BracketState,
  ): void {
    const tournamentId =
      this.tournamentService.currentTournament()?.id ??
      this.tournamentService.selectedTournamentId();

    const numericMatchId = Number(match.id.replace(/\D+/g, ''));
    if (tournamentId && Number.isFinite(numericMatchId) && numericMatchId > 0) {
      this.tournamentService.saveMatchResult({
        tournamentId,
        matchId: numericMatchId,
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

  private isDownstreamLocked(state: BracketState, match: BracketMatch): boolean {
    if (match.isThirdPlace || match.isFinal) {
      return false;
    }
    const nextRound = state.rounds[match.roundIndex + 1];
    const next = nextRound?.matches[Math.floor(match.matchIndex / 2)];
    return !!next?.locked;
  }
}