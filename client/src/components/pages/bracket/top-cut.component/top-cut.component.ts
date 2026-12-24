import { NgTemplateOutlet } from '@angular/common';
import { Component, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { TournamentMatch, TournamentStanding } from '../../../../generated/socket-message';
import { TournamentService } from '../../../../services/tournament-service';
import { PlayerAvatarComponent } from '../../../shared/player-avatar.component';
import { PlayerBeybladesComponent } from '../../../shared/player-beyblades/player-beyblades.component';
import { FinishPointValue, PointButtonsComponent } from '../../../shared/point-buttons.component';
import { EMPTY_SCORE, reconciled, ScoreDraft, withFinish, withTypedPoints } from '../scoring.util';
import {
  BracketMatch,
  buildEmptyBracket,
  clampTopCutSize,
  hydrateBracketFromMatches,
  nextPowerOfTwo,
  seedPlayersIntoBracket,
  toBackendScoreOrder,
} from './bracket.util';
import { extractPlayers } from './player.adapter';

type Side = 'A' | 'B';
type ViewMode = 'bracket' | 'table';

interface MatchDraft {
  a: ScoreDraft;
  b: ScoreDraft;
}

/** Without an entry, a match shows its saved result. Keyed by server match id. */
interface MatchEntry {
  draft: MatchDraft;
  /** Reopened to correct a result that was already saved. */
  correcting: boolean;
  /** Score sent to the server and not yet confirmed, in the server's player order. */
  submitted: { player1Points: number; player2Points: number } | null;
  error: string | null;
}

@Component({
  selector: 'app-top-cut',
  imports: [NgTemplateOutlet, PlayerAvatarComponent, PointButtonsComponent, PlayerBeybladesComponent],
  templateUrl: './top-cut.component.html',
  styleUrl: './top-cut.component.less',
})
export class TopCutComponent {
  private readonly tournamentService = inject(TournamentService);

  readonly matches = input.required<TournamentMatch[]>();
  readonly standings = input<TournamentStanding[]>([]);
  readonly topCutSize = input<number>(0);
  readonly includeThirdPlaceMatch = input<boolean>(false);
  readonly readOnly = input<boolean>(false);

  readonly viewMode = signal<ViewMode>('bracket');
  private readonly entries = signal<ReadonlyMap<number, MatchEntry>>(new Map());

  readonly players = computed(() => extractPlayers(this.matches() ?? [], this.standings() ?? []));

  readonly size = computed(() => {
    // Persisted opening slots preserve the original size after drops.
    const openingSlots = Math.max(0, ...(this.matches() ?? [])
      .filter((match) => match.stage.toLowerCase() === 'topcut' && match.roundNumber === 1)
      .map((match) => match.bracketSlot));
    return openingSlots > 0
      ? nextPowerOfTwo(openingSlots * 2)
      : clampTopCutSize(this.topCutSize() ?? 0, this.players().length);
  });

  readonly state = computed(() => hydrateBracketFromMatches(
    seedPlayersIntoBracket(
      buildEmptyBracket(this.size(), this.includeThirdPlaceMatch()),
      this.players().slice(0, this.size()),
    ),
    this.matches() ?? [],
  ));

  readonly rounds = computed(() => this.state().rounds);
  readonly thirdPlace = computed(() => this.state().thirdPlace);
  readonly champion = computed(() => this.state().champion);
  readonly hasPlayers = computed(() => this.players().length >= 2);
  readonly tableMatches = computed(() => {
    const { rounds, thirdPlace } = this.state();
    const rows = rounds.flatMap((round) => round.matches.map((match) => ({ match, roundName: round.name })));
    return thirdPlace ? [...rows, { match: thirdPlace, roundName: '3rd place' }] : rows;
  });

  constructor() {
    // Unsaved scores survive other people's updates. An entry goes away only when the
    // server's copy shows the submitted score, or the match no longer exists.
    effect(() => {
      const byId = new Map(this.matches().map((match) => [match.id, match]));
      untracked(() => this.entries.update((entries) => new Map([...entries].filter(([id, entry]) => {
        const match = byId.get(id);
        if (!match || match.player2 === null) return false;
        const confirmed = entry.submitted !== null && match.isCompleted &&
          match.player1Points === entry.submitted.player1Points &&
          match.player2Points === entry.submitted.player2Points;
        const overtaken = match.isCompleted && !entry.correcting && entry.submitted === null;
        return !confirmed && !overtaken;
      }))));
    });

    this.tournamentService.errors$.pipe(takeUntilDestroyed()).subscribe((message) => {
      this.entries.update((entries) => new Map([...entries].map(([id, entry]) =>
        [id, entry.submitted ? { ...entry, submitted: null, error: message } : entry])));
    });
  }

  setView(mode: ViewMode): void {
    this.viewMode.set(mode);
  }

  draftFor(match: BracketMatch): MatchDraft {
    return this.entryFor(match)?.draft ?? {
      a: { ...EMPTY_SCORE, points: match.slotA.score ?? 0 },
      b: { ...EMPTY_SCORE, points: match.slotB.score ?? 0 },
    };
  }

  errorFor(match: BracketMatch): string | null {
    return this.entryFor(match)?.error ?? null;
  }

  isPending(match: BracketMatch): boolean {
    return Boolean(this.entryFor(match)?.submitted);
  }

  isCorrecting(match: BracketMatch): boolean {
    return this.entryFor(match)?.correcting ?? false;
  }

  /** The server has created this match and its score can be entered now. */
  isOpen(match: BracketMatch): boolean {
    return !this.readOnly() && match.backendMatchId !== null &&
      (!match.locked || this.isCorrecting(match)) &&
      Boolean(match.slotA.player && match.slotB.player) &&
      !match.slotA.isBye && !match.slotB.isBye;
  }

  canCorrect(match: BracketMatch): boolean {
    return !this.readOnly() && match.locked && !this.isCorrecting(match) && match.backendMatchId !== null &&
      match.backendPlayer2EntryId !== null;
  }

  isTied(match: BracketMatch): boolean {
    const { a, b } = this.draftFor(match);
    return a.points === b.points;
  }

  canConfirm(match: BracketMatch): boolean {
    return this.isOpen(match) && !this.isPending(match) && !this.isTied(match);
  }

  /** The side that won, or that is ahead in the score being entered. */
  leader(match: BracketMatch): Side | null {
    if (this.isOpen(match)) {
      const { a, b } = this.draftFor(match);
      return a.points === b.points ? null : a.points > b.points ? 'A' : 'B';
    }
    return match.slotA.isWinner ? 'A' : match.slotB.isWinner ? 'B' : null;
  }

  addFinish(match: BracketMatch, side: Side, points: FinishPointValue): void {
    this.updateSide(match, side, (draft) => withFinish(draft, points));
  }

  typeScore(match: BracketMatch, side: Side, value: string): void {
    this.updateSide(match, side, (draft) => withTypedPoints(draft, value));
  }

  resetSide(match: BracketMatch, side: Side): void {
    this.updateSide(match, side, () => EMPTY_SCORE);
  }

  startCorrection(match: BracketMatch): void {
    if (this.canCorrect(match)) {
      this.setEntry(match, { draft: this.draftFor(match), correcting: true, submitted: null, error: null });
    }
  }

  cancelCorrection(match: BracketMatch): void {
    this.entries.update((entries) => {
      const next = new Map(entries);
      if (match.backendMatchId !== null) next.delete(match.backendMatchId);
      return next;
    });
  }

  confirm(match: BracketMatch): void {
    const matchId = match.backendMatchId;
    if (matchId === null || !this.canConfirm(match)) return;

    const draft = this.draftFor(match);
    const a = reconciled(draft.a);
    const b = reconciled(draft.b);
    const correcting = this.isCorrecting(match);
    const tournamentId = this.matches()[0].tournamentId;

    let points: { player1Points: number; player2Points: number };
    try {
      points = toBackendScoreOrder(match, a.points, b.points);
    } catch {
      this.setEntry(match, { draft, correcting, submitted: null, error: 'This match changed. Check the players and try again.' });
      return;
    }

    const [one, two] = match.slotA.player?.entryId === match.backendPlayer1EntryId ? [a, b] : [b, a];
    // Record the submission first: an offline error arrives synchronously.
    this.setEntry(match, { draft, correcting, submitted: points, error: null });
    this.tournamentService.saveMatchResult({
      tournamentId,
      matchId,
      ...points,
      player1ThreePointFinishes: one.three,
      player1TwoPointFinishes: one.two,
      player1OnePointFinishes: one.one,
      player2ThreePointFinishes: two.three,
      player2TwoPointFinishes: two.two,
      player2OnePointFinishes: two.one,
    });
  }

  private entryFor(match: BracketMatch): MatchEntry | undefined {
    return match.backendMatchId === null ? undefined : this.entries().get(match.backendMatchId);
  }

  private setEntry(match: BracketMatch, entry: MatchEntry): void {
    const id = match.backendMatchId;
    if (id !== null) this.entries.update((entries) => new Map(entries).set(id, entry));
  }

  private updateSide(match: BracketMatch, side: Side, change: (draft: ScoreDraft) => ScoreDraft): void {
    if (!this.isOpen(match) || this.isPending(match)) return;
    const { a, b } = this.draftFor(match);
    this.setEntry(match, {
      draft: side === 'A' ? { a: change(a), b } : { a, b: change(b) },
      correcting: this.isCorrecting(match),
      submitted: null,
      error: null,
    });
  }
}
