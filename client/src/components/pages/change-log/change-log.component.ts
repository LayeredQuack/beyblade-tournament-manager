import { DatePipe } from '@angular/common';
import { Component, computed, effect, inject, linkedSignal, OnInit, resource, signal, untracked } from '@angular/core';
import {
  GetTournamentChangesRequestPayload,
  SocketMessageTypes,
  TournamentChangeEntry,
  TournamentChangesLoadedResponsePayload,
  UndoTournamentChangeRequestPayload,
} from '../../../generated/socket-message';
import { SocketCommandService } from '../../../services/socket-command.service';
import { TournamentService } from '../../../services/tournament-service';

/** Who changed what, and a way to take it back. */
@Component({
  selector: 'app-change-log',
  imports: [DatePipe],
  template: `
    <header>
      <div>
        <h1>Change log</h1>
        <p>Undo takes back the newest change, together with everything it caused, such as a new round. Undo again to go further back.</p>
      </div>
      @if (events().length > 0) {
        <label>
          Tournament
          <select class="form-select arena-input" (change)="choose($event)">
            @for (event of events(); track event.id) {
              <option [value]="event.id" [selected]="event.id === tournamentId()">{{ event.name }}{{ event.status === 'Completed' ? ' (finished)' : '' }}</option>
            }
          </select>
        </label>
      }
    </header>

    @if (problem() || log.error()?.message; as message) { <p class="problem" role="alert">{{ message }}</p> }
    <p class="visually-hidden" role="status">{{ done() }}</p>

    <ol>
      @for (change of changes(); track change.id) {
        <li [class.undone]="change.undoneAt">
          <time [attr.datetime]="change.createdAt">{{ change.createdAt | date: 'MMM d, HH:mm:ss' }}</time>
          <div class="what">
            <strong>{{ change.description }}</strong>
            <span>{{ change.operatorName }}@if (change.undoneAt) {, undone by {{ change.undoneBy }}}</span>
          </div>
          @if (change.canUndo) {
            @if (confirming() === change.id) {
              <div class="buttons">
                <button type="button" class="btn btn-danger btn-sm" [disabled]="busy()" (click)="undo(change)">
                  {{ busy() ? 'Undoing…' : 'Yes, undo this' }}
                </button>
                <button type="button" class="btn btn-outline-secondary btn-sm" [disabled]="busy()" (click)="confirming.set(null)">Keep</button>
              </div>
            } @else {
              <button type="button" class="btn btn-outline-danger btn-sm" (click)="confirming.set(change.id)">Undo</button>
            }
          }
        </li>
      } @empty {
        <li>{{ events().length === 0 ? 'No tournaments yet.' : 'Nothing has been changed yet.' }}</li>
      }
    </ol>
  `,
  styles: `
    header { display: flex; flex-wrap: wrap; align-items: end; justify-content: space-between; gap: 1rem; margin-bottom: 1.3rem; }
    header > div { max-width: 44rem; }
    h1 { margin: 0; color: var(--arena-text-bright); font-family: var(--arena-display); font-size: 1.9rem; }
    header p { margin: 0; }
    label { font-weight: 700; }
    ol { margin: 0; padding: 0; list-style: none; background: var(--arena-surface); border: var(--arena-card-border); box-shadow: var(--arena-card-shadow); }
    li { display: flex; flex-wrap: wrap; align-items: center; gap: .3rem 1.2rem; min-height: 4rem; padding: .6rem 1.1rem; }
    li + li { border-top: 1px solid var(--arena-border); }
    time, .what span { color: var(--arena-muted); }
    time { min-width: 8.5rem; font-variant-numeric: tabular-nums; }
    .what { flex: 1 1 16rem; min-width: 0; line-height: 1.2; }
    .what strong { display: block; color: var(--arena-text-bright); font-size: 1.25rem; overflow-wrap: anywhere; }
    .undone strong { color: var(--arena-muted); text-decoration: line-through; }
    .buttons { display: flex; gap: .5rem; }
    .problem { padding: .6rem 1rem; color: #fff; background: #b3172a; font-weight: 700; }
  `,
})
export class ChangeLogComponent implements OnInit {
  private readonly tournaments = inject(TournamentService);
  private readonly commands = inject(SocketCommandService);

  /** Finished events are included: a wrong final is noticed after it has been saved. */
  protected readonly events = computed(() => {
    const active = this.tournaments.activeTournaments();
    const past = this.tournaments.pastTournaments()?.tournaments ?? [];
    return [...active, ...past.filter((event) => !active.some((item) => item.id === event.id))].slice(0, 25);
  });
  protected readonly tournamentId = linkedSignal<number | null>(
    () => this.tournaments.selectedTournamentId() ?? this.events()[0]?.id ?? null,
  );

  protected readonly log = resource({
    params: () => {
      const tournamentId = this.tournamentId();
      return this.tournaments.connectionStatus() === 'connected' && tournamentId ? tournamentId : undefined;
    },
    loader: async ({ params: tournamentId }) => {
      const payload: GetTournamentChangesRequestPayload = { tournamentId };
      const reply = await this.commands.request<TournamentChangesLoadedResponsePayload>(
        SocketMessageTypes.getTournamentChanges, payload);
      if (!reply.ok) throw new Error(reply.message);
      return reply.payload.changes;
    },
  });
  /** Keeps the list on screen while a newer one is on its way. */
  protected readonly changes = computed<TournamentChangeEntry[]>(() => (this.log.hasValue() ? this.log.value() : []));

  protected readonly confirming = signal<number | null>(null);
  protected readonly busy = signal(false);
  protected readonly problem = signal('');
  protected readonly done = signal('');

  constructor() {
    // Another operator may be entering results while this page is open.
    effect(() => {
      this.tournaments.currentTournament();
      untracked(() => this.log.reload());
    });
  }

  ngOnInit(): void {
    this.tournaments.requestPastTournaments(25);
  }

  protected choose(event: Event): void {
    this.confirming.set(null);
    this.problem.set('');
    this.tournamentId.set(Number((event.target as HTMLSelectElement).value));
  }

  protected async undo(change: TournamentChangeEntry): Promise<void> {
    const tournamentId = this.tournamentId();
    if (tournamentId === null || this.busy()) return;
    this.busy.set(true);
    this.problem.set('');
    const payload: UndoTournamentChangeRequestPayload = { tournamentId, changeId: change.id };
    const result = await this.commands.send(SocketMessageTypes.undoTournamentChange, payload);
    this.busy.set(false);
    this.confirming.set(null);
    if (result.ok) this.done.set(`Undone: ${change.description}`);
    else this.problem.set(result.message);
    this.log.reload();
    this.tournaments.requestPastTournaments(25);
  }
}
