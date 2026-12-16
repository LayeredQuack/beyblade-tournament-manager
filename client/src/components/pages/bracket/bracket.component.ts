import { Component, computed, inject, OnInit, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { CommonModule } from '@angular/common';
import { NgbAlertModule } from '@ng-bootstrap/ng-bootstrap';
import { TournamentService } from '../../../services/tournament-service';
import { SwissDisplayComponent } from './swiss/swiss-display.component/swiss-display.component';
import { TopCutComponent, TopCutMatchResult } from './top-cut.component/top-cut.component';
import { BracketPlayer } from './top-cut.component/bracket.util';
import {
  TournamentMatch,
  TournamentStanding,
  TournamentSummary,
} from '../../../generated/socket-message';
import { SwissMatchSaveEvent } from './swiss/swiss-row.component/swiss-row.component';
import { ActiveTournamentSelectorComponent } from '../../shared/active-tournament-selector.component';

@Component({
  selector: 'app-bracket',
  standalone: true,
  imports: [
    CommonModule,
    NgbAlertModule,
    ActiveTournamentSelectorComponent,
    SwissDisplayComponent,
    TopCutComponent,
  ],
  templateUrl: './bracket.component.html',
  styleUrl: './bracket.component.less',
})
export class BracketComponent implements OnInit {
  private readonly tournamentService = inject(TournamentService);

  protected readonly activeTournaments = this.tournamentService.activeTournaments;
  protected readonly selectedTournamentId = this.tournamentService.selectedTournamentId;
  protected readonly tournament = this.tournamentService.currentTournament;

  protected readonly statusMessage = signal<string | null>(null);
  protected readonly errorMessage = signal<string | null>(null);

  protected readonly summary = computed<TournamentSummary | null>(
    () => this.tournament()?.tournament ?? null
  );

  protected readonly isEliminationStage = computed(() => {
    const snap = this.tournament();
    if (!snap) {
      return false;
    }
    const info = snap.tournament;
    if (info.status === 'TopCut' || info.status === 'Completed') {
      return true;
    }
    if (info.swissRoundsTotal === 0) {
      return true;
    }
    return snap.matches.some(
      (m: TournamentMatch) => m.stage.toLowerCase() !== 'swiss'
    );
  });

  protected readonly rankedStandings = computed<TournamentStanding[]>(() => {
    const entries = [...(this.tournament()?.standings ?? [])];
    return entries.sort((a, b) => {
      if (a.player.isEliminated !== b.player.isEliminated) {
        return a.player.isEliminated ? 1 : -1;
      }
      if (b.wins !== a.wins) {
        return b.wins - a.wins;
      }
      const diffA = a.pointsGiven - a.pointsReceived;
      const diffB = b.pointsGiven - b.pointsReceived;
      if (diffB !== diffA) {
        return diffB - diffA;
      }
      if (b.pointsGiven !== a.pointsGiven) {
        return b.pointsGiven - a.pointsGiven;
      }
      return a.player.seed - b.player.seed;
    });
  });

  constructor() {
    this.tournamentService.errors$
      .pipe(takeUntilDestroyed())
      .subscribe((message) => {
        this.errorMessage.set(message);
      });
  }

  ngOnInit(): void {
    this.tournamentService.connect();
    const selectedId = this.selectedTournamentId();
    if (selectedId !== null) {
      this.tournamentService.requestTournamentDetail(selectedId);
    }
  }

  protected onTournamentSelected(id: number | null): void {
    this.statusMessage.set(null);
    this.errorMessage.set(null);
    this.tournamentService.selectTournament(id);
  }

  protected onSaveSwissMatch(event: SwissMatchSaveEvent): void {
    const info = this.summary();
    if (!info) {
      return;
    }

    this.errorMessage.set(null);
    this.statusMessage.set(`Saved match #${event.matchId} result.`);
    this.tournamentService.saveMatchResult({
      tournamentId: info.id,
      matchId: event.matchId,
      player1Points: event.player1Points,
      player2Points: event.player2Points,
      winnerEntryId: event.winnerEntryId,
    });
  }

  protected onCancelSwissMatchEdit(matchId: number): void {
    this.statusMessage.set(`Cancelled changes for match #${matchId}.`);
  }

  protected onTopCutMatchResult(event: TopCutMatchResult): void {
    this.errorMessage.set(null);
    this.statusMessage.set(
      `Recorded top-cut result (${event.player1Points} - ${event.player2Points}).`
    );
  }

  protected onChampionChange(champion: BracketPlayer | null): void {
    if (champion) {
      this.statusMessage.set(`Tournament Champion: ${champion.displayName}!`);
    }
  }
}