import { Component, computed, input } from '@angular/core';
import { TournamentMatch, TournamentSnapshot } from '../../../generated/socket-message';
import { bladerStatus } from '../../../utils/match-queue';
import { matchStageName, podiumOf } from '../../../utils/tournament-stage';

/** The one line a player looks for: where to go now, or how long to wait. */
@Component({
  selector: 'app-blader-status',
  template: `
    <section class="status" [class]="status().kind" aria-live="polite" aria-label="What is next">
      @switch (status().kind) {
        @case ('playing') {
          <p class="lead">You are up!</p>
          <h2>Stadium {{ stadium() }}</h2>
          <p class="versus">against <strong>{{ opponent() }}</strong></p>
          <p>{{ stage() }}</p>
        }
        @case ('queued') {
          <p class="lead">{{ position() === 1 ? 'Get ready' : 'Coming up' }}</p>
          <h2>{{ position() === 1 ? 'You are next' : (position() - 1) + (position() === 2 ? ' match before yours' : ' matches before yours') }}</h2>
          <p class="versus">against <strong>{{ opponent() }}</strong></p>
          <p>{{ stage() }}</p>
        }
        @case ('bye') {
          <p class="lead">This round</p>
          <h2>You have a bye</h2>
          <p>You move on without playing. The next round starts when everyone else has finished.</p>
        }
        @case ('waiting') {
          <p class="lead">Finished for this round</p>
          <h2>Waiting for the others</h2>
          <p>{{ openMatches() }} {{ openMatches() === 1 ? 'match' : 'matches' }} left before the next round.</p>
        }
        @case ('eliminated') {
          <p class="lead">Your run is over</p>
          <h2>Well fought!</h2>
          <p>Stay for the final and cheer on the others.</p>
        }
        @case ('dropped') {
          <p class="lead">You have left this tournament</p>
          <h2>See you next time</h2>
        }
        @case ('finished') {
          <p class="lead">Tournament complete</p>
          <h2>{{ result() }}</h2>
        }
      }
    </section>
  `,
  styles: `
    .status {
      padding: 1.4rem 1.4rem 1.5rem; color: #fff; background: #16206e; border: var(--arena-card-border);
      box-shadow: var(--arena-card-shadow);
    }
    p { margin: 0; font-size: 1.25rem; }
    .lead { font-weight: 800; }
    h2 { margin: .1rem 0 .3rem; color: #fff; font-size: clamp(2.2rem, 11vw, 4.2rem); line-height: 1.05; overflow-wrap: anywhere; }
    .versus { font-size: 1.6rem; }
    .playing { color: #14163a; background: #ffc72e; }
    .playing h2 { color: #14163a; }
    .queued { background: #0a4fc4; }
    .eliminated, .dropped { background: #3b4170; }
  `,
})
export class BladerStatusComponent {
  readonly snapshot = input.required<TournamentSnapshot>();
  readonly entryId = input.required<number>();

  protected readonly status = computed(() => bladerStatus(this.snapshot(), this.entryId()));
  private readonly match = computed<TournamentMatch | null>(() => {
    const status = this.status();
    return status.kind === 'playing' || status.kind === 'queued' ? status.match : null;
  });
  protected readonly stadium = computed(() => this.match()?.stadium ?? 0);
  protected readonly position = computed(() => this.match()?.queuePosition ?? 0);
  protected readonly openMatches = computed(() => {
    const status = this.status();
    return status.kind === 'waiting' ? status.openMatches : 0;
  });
  protected readonly stage = computed(() => {
    const match = this.match();
    return match ? matchStageName(this.snapshot(), match) : '';
  });
  protected readonly opponent = computed(() => {
    const match = this.match();
    if (!match) return '';
    return (match.player1.entryId === this.entryId() ? match.player2 : match.player1)?.displayName ?? '';
  });
  protected readonly result = computed(() => {
    const podium = podiumOf(this.snapshot());
    if (podium?.champion.entryId === this.entryId()) return 'You are the champion!';
    if (podium?.runnerUp?.entryId === this.entryId()) return '2nd place';
    if (podium?.third?.entryId === this.entryId()) return '3rd place';
    return podium ? `${podium.champion.displayName} wins` : 'Thanks for playing';
  });
}
