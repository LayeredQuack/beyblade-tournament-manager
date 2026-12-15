import { Component, computed, effect, input, output, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { TournamentMatchItem } from '../../../../../model/tournament-detail.model';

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
  readonly match = input.required<TournamentMatchItem>();
  readonly saveMatch = output<SwissMatchSaveEvent>();
  readonly cancelEdit = output<number>();

  protected readonly isEditing = signal(false);
  protected readonly draftP1Points = signal(0);
  protected readonly draftP2Points = signal(0);
  protected readonly draftWinnerEntryId = signal<number | null>(null);

  protected readonly winnerLabel = computed(() => {
    const m = this.match();
    if (!m.isCompleted && m.winnerEntryId === null) {
      return 'Pending';
    }
    if (m.winnerEntryId === m.player1EntryId) {
      return m.player1Name;
    }
    if (m.player2EntryId !== null && m.winnerEntryId === m.player2EntryId) {
      return m.player2Name;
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

  private resetDraftFromMatch(m: TournamentMatchItem): void {
    this.draftP1Points.set(m.player1Points);
    this.draftP2Points.set(m.player2Points);
    this.draftWinnerEntryId.set(m.winnerEntryId);
  }
}