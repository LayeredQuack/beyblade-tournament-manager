import { Component, computed, inject, input } from '@angular/core';
import { TournamentMatch, TournamentSnapshot } from '../../generated/socket-message';
import { ServerInfoService } from '../../services/server-info.service';
import { playingNow, waitingMatches } from '../../utils/match-queue';
import { matchStageName } from '../../utils/tournament-stage';
import { QrCodeComponent } from './qr-code.component';

const MAX_ON_DECK = 3;

/** Who plays where right now and who should get ready. Made to be read from across the room. */
@Component({
  selector: 'app-stadium-board',
  imports: [QrCodeComponent],
  template: `
    @if (playing().length > 0) {
      <section class="board" aria-label="Stadiums">
        <div class="stadiums">
          @for (match of playing(); track match.id) {
            <article class="stadium">
              <h3>Stadium {{ match.stadium }} <small>{{ stageName(match) }}</small></h3>
              <p><span class="blue">{{ match.player1.displayName }}</span>&ngsp;<i>vs</i>&ngsp;<span class="red">{{ match.player2?.displayName }}</span></p>
            </article>
          }
        </div>
        @if (onDeck().length > 0) {
          <div class="deck">
            <h3>On deck</h3>
            <ol>
              @for (match of onDeck(); track match.id) {
                <li>{{ match.player1.displayName }} <i>vs</i> {{ match.player2?.displayName }}</li>
              }
            </ol>
            @if (more() > 0) { <p>and {{ more() }} more this round</p> }
          </div>
        }
        @if (showJoinCode() && joinUrl(); as url) {
          <div class="join">
            <app-qr-code [value]="url" />
            <p>Follow on<br />your phone</p>
          </div>
        }
      </section>
    }
  `,
  styles: `
    .board {
      display: flex; gap: 1.2rem; margin-bottom: 1.75rem; padding: 1rem 1.2rem; align-items: stretch;
      background: var(--arena-surface); border: var(--arena-card-border); box-shadow: var(--arena-card-shadow);
    }
    .stadiums { flex: 1; display: grid; grid-template-columns: repeat(auto-fit, minmax(min(100%, 17rem), 1fr)); gap: .8rem 1.4rem; }
    .stadium { padding-left: .9rem; border-left: 6px solid #ffc72e; }
    h3 { margin: 0; color: var(--arena-gold-text); font-family: var(--arena-display); font-size: 1.15rem; }
    small { color: var(--arena-muted); font: 700 1.05rem 'Barlow Condensed', sans-serif; }
    p { margin: 0; }
    i { color: var(--arena-muted); font-style: normal; font-size: .75em; }
    .stadium p { color: var(--arena-text-bright); font-size: clamp(1.5rem, 2.6vw, 2.4rem); font-weight: 800; line-height: 1.15; overflow-wrap: anywhere; }
    .deck { min-width: 14rem; padding-left: 1.2rem; border-left: 1px solid var(--arena-border); }
    ol { margin: 0; padding: 0; list-style: none; font-size: 1.3rem; font-weight: 700; }
    .deck p { color: var(--arena-muted); }
    .join { display: flex; align-items: center; gap: .7rem; font-weight: 700; line-height: 1.15; }
    app-qr-code { width: 7rem; }
    @media (max-width: 767.98px) {
      .board { flex-direction: column; }
      .deck { padding: .8rem 0 0; border-left: 0; border-top: 1px solid var(--arena-border); }
    }
    /* Only big screens invite others; a phone is already there. */
    @media (max-width: 1199.98px) { .join { display: none; } }
  `,
})
export class StadiumBoardComponent {
  private readonly server = inject(ServerInfoService);

  readonly snapshot = input.required<TournamentSnapshot>();
  readonly showJoinCode = input(false);

  protected readonly playing = computed(() => playingNow(this.snapshot()));
  private readonly waiting = computed(() => waitingMatches(this.snapshot()));
  protected readonly onDeck = computed(() => this.waiting().slice(0, MAX_ON_DECK));
  protected readonly more = computed(() => this.waiting().length - this.onDeck().length);
  protected readonly joinUrl = computed(() => this.server.joinUrls()[0] ?? null);

  protected stageName(match: TournamentMatch): string {
    return matchStageName(this.snapshot(), match);
  }
}
