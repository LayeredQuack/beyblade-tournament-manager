import { Component, computed, effect, inject, OnInit, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { NgbAlertModule } from '@ng-bootstrap/ng-bootstrap';
import { TournamentService } from '../../../services/tournament-service';
import { SwissDisplayComponent } from './swiss/swiss-display.component/swiss-display.component';
import { TopCutComponent } from './top-cut.component/top-cut.component';
import { TournamentStanding } from '../../../generated/socket-message';
import { SwissMatchSaveEvent } from './swiss/swiss-row.component/swiss-row.component';
import { ActiveTournamentSelectorComponent } from '../../shared/active-tournament-selector.component';
import { sortTournamentStandings } from './standings.util';
import { StageBannerComponent } from './stage-banner.component';
import { StandingsTableComponent } from './standings-table.component';

type StageView = 'swiss' | 'top-cut';

@Component({
  selector: 'app-bracket',
  imports: [
    RouterLink,
    NgbAlertModule,
    ActiveTournamentSelectorComponent,
    StageBannerComponent,
    StandingsTableComponent,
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

  protected readonly errorMessage = signal<string | null>(null);
  protected readonly activeStageView = signal<StageView>('swiss');

  protected readonly hasTopCut = computed(
    () => this.tournament()?.matches.some((match) => match.stage.toLowerCase() !== 'swiss') ?? false,
  );
  protected readonly hasSwiss = computed(() => (this.tournament()?.tournament.swissRoundsTotal ?? 0) > 0);

  protected readonly rankedStandings = computed<TournamentStanding[]>(() =>
    sortTournamentStandings(this.tournament()?.standings ?? []),
  );

  /** The selector is only worth showing when there is something to choose between. */
  protected readonly showSelector = computed(() => {
    const others = this.activeTournaments().filter((item) => item.id !== this.selectedTournamentId());
    return others.length > 0;
  });

  /** Changes only when the event or its stage does, so an operator's chosen tab sticks. */
  private readonly stageKey = computed(() => `${this.selectedTournamentId()}:${this.hasTopCut()}`);

  constructor() {
    this.tournamentService.errors$
      .pipe(takeUntilDestroyed())
      .subscribe((message) => this.errorMessage.set(message));

    effect(() => {
      const [, hasTopCut] = this.stageKey().split(':');
      this.activeStageView.set(hasTopCut === 'true' ? 'top-cut' : 'swiss');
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
    this.errorMessage.set(null);
    this.tournamentService.selectTournament(id);
  }

  protected onSaveSwissMatch(event: SwissMatchSaveEvent): void {
    const tournamentId = this.tournament()?.tournament.id;
    if (tournamentId === undefined) return;
    this.errorMessage.set(null);
    this.tournamentService.saveMatchResult({ tournamentId, ...event });
  }
}
