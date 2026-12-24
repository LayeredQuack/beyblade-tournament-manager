import { Component, computed, effect, inject, input, output, signal, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { TournamentMatch } from '../../../../../generated/socket-message';
import { TournamentService } from '../../../../../services/tournament-service';
import { PlayerAvatarComponent } from '../../../../shared/player-avatar.component';
import { PlayerBeybladesComponent } from '../../../../shared/player-beyblades/player-beyblades.component';
import { PointButtonsComponent } from '../../../../shared/point-buttons.component';
import { EMPTY_SCORE, reconciled, ScoreDraft, withFinish, withTypedPoints } from '../../scoring.util';

export interface SwissMatchSaveEvent {
  matchId: number;
  player1Points: number;
  player2Points: number;
  player1ThreePointFinishes: number;
  player1TwoPointFinishes: number;
  player1OnePointFinishes: number;
  player2ThreePointFinishes: number;
  player2TwoPointFinishes: number;
  player2OnePointFinishes: number;
  winnerEntryId: number | null;
}

/** One Swiss battle: blue corner against red corner, with score entry in place. */
@Component({
  selector: 'app-swiss-row',
  imports: [PointButtonsComponent, PlayerBeybladesComponent, PlayerAvatarComponent],
  templateUrl: './swiss-row.component.html',
  styleUrl: './swiss-row.component.less',
})
export class SwissRowComponent {
  readonly match = input.required<TournamentMatch>();
  readonly readOnly = input<boolean>(false);
  readonly saveMatch = output<SwissMatchSaveEvent>();
  readonly cancelEdit = output<number>();

  protected readonly isEditing = signal(false);
  protected readonly isSaving = signal(false);
  protected readonly errorMessage = signal<string | null>(null);
  protected readonly draft1 = signal<ScoreDraft>(EMPTY_SCORE);
  protected readonly draft2 = signal<ScoreDraft>(EMPTY_SCORE);
  private submitted: { points1: number; points2: number } | null = null;

  protected readonly isBye = computed(() => this.match().isBye || this.match().player2 === null);
  protected readonly canEdit = computed(() => !this.readOnly() && !this.isBye());
  protected readonly player1Name = computed(
    () => this.match().player1.displayName || this.match().player1.username,
  );
  protected readonly player2Name = computed(() => {
    const player = this.match().player2;
    return player ? player.displayName || player.username : 'Bye';
  });

  protected readonly isTied = computed(() => this.draft1().points === this.draft2().points);

  /** 1 or 2 while someone is ahead (or has won), otherwise null. */
  protected readonly leader = computed<1 | 2 | null>(() => {
    if (this.isEditing()) {
      if (this.isTied()) return null;
      return this.draft1().points > this.draft2().points ? 1 : 2;
    }
    const match = this.match();
    if (match.winnerEntryId === null) return null;
    return match.winnerEntryId === match.player1.entryId ? 1 : 2;
  });

  constructor() {
    effect(() => {
      const match = this.match();
      untracked(() => this.onMatchUpdated(match));
    });

    inject(TournamentService).errors$.pipe(takeUntilDestroyed()).subscribe((message) => {
      if (!this.isSaving()) return;
      // Keep the entered score so the operator can simply try again.
      this.isSaving.set(false);
      this.submitted = null;
      this.errorMessage.set(message);
    });
  }

  protected enterEdit(): void {
    if (!this.canEdit()) return;
    this.resetDraft(this.match());
    this.errorMessage.set(null);
    this.isEditing.set(true);
  }

  protected addFinish(player: 1 | 2, points: 3 | 2 | 1): void {
    this.draftFor(player).update((draft) => withFinish(draft, points));
    this.errorMessage.set(null);
  }

  protected typeScore(player: 1 | 2, event: Event): void {
    const value = (event.target as HTMLInputElement).value;
    this.draftFor(player).update((draft) => withTypedPoints(draft, value));
    this.errorMessage.set(null);
  }

  protected resetPlayer(player: 1 | 2): void {
    this.draftFor(player).set(EMPTY_SCORE);
  }

  protected onCancel(): void {
    this.resetDraft(this.match());
    this.errorMessage.set(null);
    this.isEditing.set(false);
    this.cancelEdit.emit(this.match().id);
  }

  protected onSave(): void {
    if (this.isSaving()) return;
    if (this.isTied()) {
      this.errorMessage.set('A battle needs a winner. Scores cannot be tied.');
      return;
    }

    const match = this.match();
    const one = reconciled(this.draft1());
    const two = reconciled(this.draft2());
    this.submitted = { points1: one.points, points2: two.points };
    this.errorMessage.set(null);
    this.isSaving.set(true);
    this.saveMatch.emit({
      matchId: match.id,
      player1Points: one.points,
      player2Points: two.points,
      player1ThreePointFinishes: one.three,
      player1TwoPointFinishes: one.two,
      player1OnePointFinishes: one.one,
      player2ThreePointFinishes: two.three,
      player2TwoPointFinishes: two.two,
      player2OnePointFinishes: two.one,
      winnerEntryId: one.points > two.points ? match.player1.entryId : match.player2?.entryId ?? null,
    });
  }

  private onMatchUpdated(match: TournamentMatch): void {
    // The editor closes only once the server's own copy shows the submitted score.
    if (
      this.submitted &&
      match.isCompleted &&
      match.player1Points === this.submitted.points1 &&
      match.player2Points === this.submitted.points2
    ) {
      this.submitted = null;
      this.isSaving.set(false);
      this.isEditing.set(false);
    }
    if (match.player2 === null) this.isEditing.set(false);
    if (!this.isEditing()) this.resetDraft(match);
  }

  private draftFor(player: 1 | 2) {
    return player === 1 ? this.draft1 : this.draft2;
  }

  private resetDraft(match: TournamentMatch): void {
    this.draft1.set({
      points: match.player1Points ?? 0,
      three: match.player1ThreePointFinishes,
      two: match.player1TwoPointFinishes,
      one: match.player1OnePointFinishes,
    });
    this.draft2.set({
      points: match.player2Points ?? 0,
      three: match.player2ThreePointFinishes,
      two: match.player2TwoPointFinishes,
      one: match.player2OnePointFinishes,
    });
  }
}
