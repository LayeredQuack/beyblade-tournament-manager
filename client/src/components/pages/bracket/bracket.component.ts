import { Component, computed, effect, inject, OnInit, signal } from '@angular/core';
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
import { sortTournamentStandings } from './standings.util';

type StageView = 'swiss' | 'top-cut';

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
  protected readonly activeStageView = signal<StageView>('swiss');

  protected readonly summary = computed<TournamentSummary | null>(
    () => this.tournament()?.tournament ?? null
  );

  protected readonly isEliminationStage = computed(() => {
    const snap = this.tournament();
    if (!snap) {
      return false;
    }
    const info = snap.tournament;
    if (info.status === 'TopCut') {
      return true;
    }
    if (info.swissRoundsTotal === 0) {
      return true;
    }
    return snap.matches.some(
      (m: TournamentMatch) => m.stage.toLowerCase() !== 'swiss'
    );
  });

  protected readonly hasSwissMatches = computed(() => {
    const snap = this.tournament();
    if (!snap) {
      return false;
    }
    return (
      snap.tournament.swissRoundsTotal > 0 ||
      snap.matches.some((m: TournamentMatch) => m.stage.toLowerCase() === 'swiss')
    );
  });

  protected readonly rankedStandings = computed<TournamentStanding[]>(() =>
    sortTournamentStandings(this.tournament()?.standings ?? [])
  );

  constructor() {
    this.tournamentService.errors$
      .pipe(takeUntilDestroyed())
      .subscribe((message) => {
        this.errorMessage.set(message);
      });

    effect(() => {
      const snap = this.tournament();
      if (!snap) {
        this.activeStageView.set('swiss');
        return;
      }
      this.activeStageView.set(this.isEliminationStage() ? 'top-cut' : 'swiss');
    });
  }

  ngOnInit(): void {
    this.tournamentService.connect();
    const selectedId = this.selectedTournamentId();
    if (selectedId !== null) {
      this.tournamentService.requestTournamentDetail(selectedId);
    }
  }

  protected setStageView(view: StageView): void {
    this.activeStageView.set(view);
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
      player1ThreePointFinishes: event.player1ThreePointFinishes,
      player1TwoPointFinishes: event.player1TwoPointFinishes,
      player1OnePointFinishes: event.player1OnePointFinishes,
      player2ThreePointFinishes: event.player2ThreePointFinishes,
      player2TwoPointFinishes: event.player2TwoPointFinishes,
      player2OnePointFinishes: event.player2OnePointFinishes,
      winnerEntryId: event.winnerEntryId,
    });
  }

  protected onCancelSwissMatchEdit(matchId: number): void {
    this.statusMessage.set(`Cancelled changes for match #${matchId}.`);
  }

  protected onTopCutMatchResult(event: TopCutMatchResult): void {
    this.errorMessage.set(null);
    this.statusMessage.set(
      `Submitted top-cut result (${event.player1Points} - ${event.player2Points}); waiting for server confirmation.`
    );
  }

  protected onChampionChange(champion: BracketPlayer | null): void {
    if (champion) {
      this.statusMessage.set(`Tournament Champion: ${champion.displayName}!`);
    }
  }
}