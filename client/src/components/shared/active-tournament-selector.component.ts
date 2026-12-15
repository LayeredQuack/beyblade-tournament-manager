import { Component, computed, input, output } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { ActiveTournamentSummary } from '../../model/active-tournament-summary.model';

@Component({
  selector: 'app-active-tournament-selector',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterLink],
  templateUrl: './active-tournament-selector.component.html',
  styleUrl: './active-tournament-selector.component.less'
})
export class ActiveTournamentSelectorComponent {
  readonly tournaments = input.required<ActiveTournamentSummary[]>();
  readonly selectedTournamentId = input<number | null>(null);
  readonly showOpenBracket = input<boolean>(true);
  readonly emptyHint = input<string>('Create a tournament below to activate it.');

  readonly tournamentSelected = output<number | null>();

  protected readonly selectedTournament = computed(() =>
    this.tournaments().find((t) => t.id === this.selectedTournamentId()) ?? null
  );

  protected onSelectionChange(value: string | number): void {
    const parsed = Number(value);
    this.tournamentSelected.emit(Number.isNaN(parsed) || value === '' ? null : parsed);
  }
}