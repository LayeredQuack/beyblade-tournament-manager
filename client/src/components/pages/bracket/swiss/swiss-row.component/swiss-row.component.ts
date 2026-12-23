import { Component, computed, effect, input, output, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { TournamentMatch } from '../../../../../generated/socket-message';
import { PointButtonsComponent } from '../../../../shared/point-buttons.component';
import { PlayerBeybladesComponent } from '../../../../shared/player-beyblades/player-beyblades.component';
import { addFinishPoints } from '../../scoring.util';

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

@Component({
  selector: 'tr[app-swiss-row]',
  standalone: true,
  imports: [CommonModule, FormsModule, PointButtonsComponent, PlayerBeybladesComponent],
  templateUrl: './swiss-row.component.html',
  styleUrl: './swiss-row.component.less'
})
export class SwissRowComponent {
  readonly match = input.required<TournamentMatch>();
  readonly readOnly = input<boolean>(false);
  readonly saveMatch = output<SwissMatchSaveEvent>();
  readonly cancelEdit = output<number>();

  protected readonly isEditing = signal(false);
  protected readonly draftP1Points = signal(0);
  protected readonly draftP2Points = signal(0);
  protected readonly draftP1ThreeFinishes = signal(0);
  protected readonly draftP1TwoFinishes = signal(0);
  protected readonly draftP1OneFinishes = signal(0);
  protected readonly draftP2ThreeFinishes = signal(0);
  protected readonly draftP2TwoFinishes = signal(0);
  protected readonly draftP2OneFinishes = signal(0);
  protected readonly draftWinnerEntryId = signal<number | null>(null);

  protected readonly player1EntryId = computed(() => this.match().player1.entryId);

  protected readonly player1Name = computed(
    () => this.match().player1.displayName || this.match().player1.username
  );

  protected readonly player2EntryId = computed(() => this.match().player2?.entryId ?? null);

  protected readonly isBye = computed(
    () => this.match().isBye || this.player2EntryId() === null
  );

  protected readonly player2Name = computed(() => {
    if (this.isBye()) {
      return 'BYE';
    }
    const p2 = this.match().player2;
    return p2 ? p2.displayName || p2.username : 'BYE';
  });

  protected readonly winnerLabel = computed(() => {
    const m = this.match();
    if (this.isBye()) {
      return `${this.player1Name()} (bye)`;
    }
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

  protected readonly canEdit = computed(() => !this.readOnly() && !this.isBye());

  constructor() {
    effect(() => {
      const m = this.match();
      if (!this.isEditing()) {
        this.resetDraftFromMatch(m);
      }
    });
  }

  protected enterEdit(): void {
    if (!this.canEdit()) {
      return;
    }
    this.resetDraftFromMatch(this.match());
    this.isEditing.set(true);
  }

  protected addFinish(player: 1 | 2, points: 3 | 2 | 1): void {
    if (player === 2 && this.player2EntryId() === null) {
      return;
    }

    if (player === 1) {
      this.draftP1Points.update((current) => addFinishPoints(Number(current), points));
      if (points === 3) {
        this.draftP1ThreeFinishes.update((count) => count + 1);
      } else if (points === 2) {
        this.draftP1TwoFinishes.update((count) => count + 1);
      } else {
        this.draftP1OneFinishes.update((count) => count + 1);
      }
    } else {
      this.draftP2Points.update((current) => addFinishPoints(Number(current), points));
      if (points === 3) {
        this.draftP2ThreeFinishes.update((count) => count + 1);
      } else if (points === 2) {
        this.draftP2TwoFinishes.update((count) => count + 1);
      } else {
        this.draftP2OneFinishes.update((count) => count + 1);
      }
    }

    const p1 = Number(this.draftP1Points());
    const p2 = Number(this.draftP2Points());
    const p2Id = this.player2EntryId();
    if (p1 > p2) {
      this.draftWinnerEntryId.set(this.player1EntryId());
    } else if (p2 > p1 && p2Id !== null) {
      this.draftWinnerEntryId.set(p2Id);
    }
  }

  protected resetPlayerFinishes(player: 1 | 2): void {
    if (player === 1) {
      this.draftP1ThreeFinishes.set(0);
      this.draftP1TwoFinishes.set(0);
      this.draftP1OneFinishes.set(0);
      this.draftP1Points.set(0);
    } else {
      this.draftP2ThreeFinishes.set(0);
      this.draftP2TwoFinishes.set(0);
      this.draftP2OneFinishes.set(0);
      this.draftP2Points.set(0);
    }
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
      player1ThreePointFinishes: Math.max(0, Number(this.draftP1ThreeFinishes())),
      player1TwoPointFinishes: Math.max(0, Number(this.draftP1TwoFinishes())),
      player1OnePointFinishes: Math.max(0, Number(this.draftP1OneFinishes())),
      player2ThreePointFinishes: Math.max(0, Number(this.draftP2ThreeFinishes())),
      player2TwoPointFinishes: Math.max(0, Number(this.draftP2TwoFinishes())),
      player2OnePointFinishes: Math.max(0, Number(this.draftP2OneFinishes())),
      winnerEntryId: winner
    });
    this.isEditing.set(false);
  }

  private resetDraftFromMatch(m: TournamentMatch): void {
    this.draftP1Points.set(m.player1Points ?? 0);
    this.draftP2Points.set(m.player2Points ?? 0);
    this.draftP1ThreeFinishes.set(m.player1ThreePointFinishes ?? 0);
    this.draftP1TwoFinishes.set(m.player1TwoPointFinishes ?? 0);
    this.draftP1OneFinishes.set(m.player1OnePointFinishes ?? 0);
    this.draftP2ThreeFinishes.set(m.player2ThreePointFinishes ?? 0);
    this.draftP2TwoFinishes.set(m.player2TwoPointFinishes ?? 0);
    this.draftP2OneFinishes.set(m.player2OnePointFinishes ?? 0);
    this.draftWinnerEntryId.set(m.winnerEntryId);
  }
}