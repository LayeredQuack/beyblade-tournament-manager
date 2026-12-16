import { Component, computed, effect, input, output, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { TournamentMatch } from '../../../../../generated/socket-message';

export interface SwissMatchSaveEvent {
  matchId: number;
  player1Points: number;
  player2Points: number;
  winnerEntryId: number | null;
}

@Component({
  selector: 'tr[app-swiss-row]',
  standalone: true,
  imports: [CommonModule, FormsModule],
  templateUrl: './swiss-row.component.html',
  styleUrl: './swiss-row.component.less'
})
export class SwissRowComponent {
  readonly match = input.required<TournamentMatch>();
  readonly saveMatch = output<SwissMatchSaveEvent>();
  readonly cancelEdit = output<number>();

  protected readonly isEditing = signal(false);
  protected readonly draftP1Points = signal(0);
  protected readonly draftP2Points = signal(0);
  protected readonly draftWinnerEntryId = signal<number | null>(null);

  protected readonly player1EntryId = computed(() => this.match().player1.entryId);

  protected readonly player1Name = computed(
    () => this.match().player1.displayName || this.match().player1.username
  );

  protected readonly player2EntryId = computed(() => this.match().player2?.entryId ?? null);

  protected readonly player2Name = computed(() => {
    const p2 = this.match().player2;
    if (!p2) {
      return 'BYE';
    }
    return p2.displayName || p2.username;
  });

  protected readonly winnerLabel = computed(() => {
    const m = this.match();
    if (!m.isCompleted && m.winnerEntryId === null) {
      return 'Pending';
    }
    if (m.winnerEntryId === this.player1EntryId()) {
      return this.player1Name();
    }
    const p2Id = this.player2EntryId();
    if (p2Id !== null && m.winnerEntryId === p2Id) {
      return this.player2Name();
    }
    return 'Draw';
  });

  constructor() {
    effect(() => {
      const m = this.match();
      if (!this.isEditing()) {
        this.resetDraftFromMatch(m);
      }
    });
  }

  protected enterEdit(): void {
    this.resetDraftFromMatch(this.match());
    this.isEditing.set(true);
  }

  protected onCancel(): void {
    this.resetDraftFromMatch(this.match());
    this.isEditing.set(false);
    this.cancelEdit.emit(this.match().id);
  }

  protected onSave(): void {
    const m = this.match();
    const p1 = Math.max(0, Number(this.draftP1Points()));
    const p2 = Math.max(0, Number(this.draftP2Points()));
    const winner = this.draftWinnerEntryId();

    this.saveMatch.emit({
      matchId: m.id,
      player1Points: p1,
      player2Points: p2,
      winnerEntryId: winner
    });
    this.isEditing.set(false);
  }

  private resetDraftFromMatch(m: TournamentMatch): void {
    this.draftP1Points.set(m.player1Points ?? 0);
    this.draftP2Points.set(m.player2Points ?? 0);
    this.draftWinnerEntryId.set(m.winnerEntryId);
  }
}