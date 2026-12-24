import { Component, computed, effect, inject, OnInit, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { CelebrationService } from '../../../services/celebration.service';
import { TournamentService } from '../../../services/tournament-service';
import {
  TournamentMatch,
  TournamentSnapshot,
  TournamentStanding,
  TournamentSummary,
} from '../../../generated/socket-message';
import { SwissDisplayComponent } from '../bracket/swiss/swiss-display.component/swiss-display.component';
import { TopCutComponent } from '../bracket/top-cut.component/top-cut.component';
import { StandingsTableComponent } from '../bracket/standings-table.component';
import { sortTournamentStandings } from '../bracket/standings.util';

type StageView = 'swiss' | 'top-cut';

@Component({
  selector: 'app-tournament-history-page',
  imports: [DatePipe, StandingsTableComponent, SwissDisplayComponent, TopCutComponent],
  templateUrl: './tournament-history-page.component.html',
  styleUrl: './tournament-history-page.component.less',
})
export class TournamentHistoryPageComponent implements OnInit {
  private readonly tournamentService = inject(TournamentService);
  private readonly celebrations = inject(CelebrationService);
  private requestedHistory = false;

  protected readonly history = this.tournamentService.pastTournaments;
  protected readonly selectedTournamentId = this.tournamentService.selectedHistoricalTournamentId;
  protected readonly selectedTournament = this.tournamentService.historicalTournament;
  protected readonly activeStageView = signal<StageView>('swiss');

  protected readonly rankedStandings = computed<TournamentStanding[]>(() =>
    sortTournamentStandings(this.selectedTournament()?.standings ?? []),
  );

  protected readonly hasSwissMatches = computed(() => {
    const snapshot = this.selectedTournament();
    return Boolean(
      snapshot &&
      (snapshot.tournament.swissRoundsTotal > 0 ||
        snapshot.matches.some((match: TournamentMatch) => match.stage.toLowerCase() === 'swiss')),
    );
  });

  protected readonly hasTopCutMatches = computed(() =>
    Boolean(this.selectedTournament()?.matches.some((match) => match.stage.toLowerCase() !== 'swiss')),
  );

  constructor() {
    effect(() => {
      if (this.tournamentService.connectionStatus() === 'connected' && !this.requestedHistory) {
        this.requestedHistory = true;
        this.tournamentService.requestPastTournaments(100, 0);
      }

      const snapshot = this.selectedTournament();
      if (!snapshot) {
        this.activeStageView.set('swiss');
        return;
      }
      this.activeStageView.set(this.hasTopCutMatches() ? 'top-cut' : 'swiss');
    });
  }

  ngOnInit(): void {
    this.tournamentService.connect();
  }

  protected selectTournament(tournament: TournamentSummary): void {
    this.tournamentService.selectHistoricalTournament(tournament.id);
  }

  protected crown(snapshot: TournamentSnapshot): void {
    this.celebrations.crown(snapshot);
  }

  protected clearSelection(): void {
    this.tournamentService.selectHistoricalTournament(null);
  }

  protected setStageView(view: StageView): void {
    this.activeStageView.set(view);
  }

  protected champion(snapshot: TournamentSnapshot): string {
    if (snapshot.tournament.championName) return snapshot.tournament.championName;
    const finalRound = Math.max(
      0,
      ...snapshot.matches
        .filter((match) => match.stage.toLowerCase() === 'topcut')
        .map((match) => match.roundNumber),
    );
    const final = snapshot.matches.find(
      (match) => match.stage.toLowerCase() === 'topcut' && match.roundNumber === finalRound && match.isCompleted,
    );
    if (!final?.winnerEntryId) return '—';
    return [final.player1, final.player2].find((player) => player?.entryId === final.winnerEntryId)?.displayName ?? '—';
  }
}
