import { Component, computed, inject, input } from '@angular/core';
import { TournamentSnapshot } from '../../../generated/socket-message';
import { CelebrationService } from '../../../services/celebration.service';
import { nameOf } from '../../../utils/celebrations';
import { podiumOf, tournamentStages } from '../../../utils/tournament-stage';

/** Title card for the event: what is being played, and how far it is to the crown. */
@Component({
  selector: 'app-stage-banner',
  template: `
    <section class="banner" [class.crowned]="podium()" aria-label="Tournament progress">
      <div class="kanji" lang="ja" aria-hidden="true">{{ podium() ? '優勝' : current()?.kanji }}</div>
      <div class="card-copy">
        <p class="event">{{ snapshot().tournament.name }}</p>
        @if (podium(); as winners) {
          <h2>{{ nameOf(winners.champion) }}</h2>
          <p class="status">Tournament champion</p>
          <button type="button" class="btn btn-warning mt-2" (click)="replay()">Replay the ceremony</button>
        } @else if (current(); as stage) {
          <h2>{{ stage.title }}</h2>
          <p class="status">{{ stage.finished }} of {{ stage.total }} battles finished</p>
        } @else {
          <h2>Tournament complete</h2>
        }
      </div>
      <ol class="ladder">
        @for (stage of stages(); track stage.key) {
          <li [class]="stage.state" [attr.aria-current]="stage.state === 'current' ? 'step' : null">
            <span class="pip" aria-hidden="true"></span>{{ stage.short }}
          </li>
        }
        <li class="trophy" [class.done]="podium()"><span class="pip" aria-hidden="true">★</span>Champion</li>
      </ol>
    </section>
  `,
  styles: `
    .banner {
      position: relative; isolation: isolate; overflow: hidden;
      padding: 1.5rem clamp(1rem, 3vw, 2.5rem) 1.1rem; margin-bottom: 1.75rem; color: #fff;
      background: linear-gradient(105deg, #0a4fc4 0 38%, #16206e 38.2% 62%, #c01a30 62.2%);
      border: var(--arena-card-border); box-shadow: var(--arena-card-shadow);
    }
    .banner::before {
      content: ''; position: absolute; inset: 0; z-index: -1;
      background: linear-gradient(180deg, rgba(5, 7, 34, .5), rgba(5, 7, 34, .72)),
        radial-gradient(rgba(255, 255, 255, .28) 1.2px, transparent 1.6px) 0 0 / 9px 9px;
    }
    .crowned { background: linear-gradient(105deg, #b3240a 0 38%, #d97a06 38.2% 62%, #b3240a 62.2%); }
    .kanji {
      position: absolute; right: 1rem; top: -.5rem; z-index: -1; white-space: nowrap;
      color: rgba(255, 255, 255, .15); font: 900 clamp(4rem, 11vw, 9rem) / 1 var(--arena-japanese);
    }
    p { margin: 0; }
    .event { font-size: 1.25rem; font-weight: 700; }
    h2 {
      margin: 0; color: #fff; font-family: var(--arena-display); font-size: clamp(2rem, 5vw, 4rem); line-height: 1.1;
      overflow-wrap: anywhere; text-shadow: .05em .05em 0 rgba(0, 0, 0, .5);
    }
    .status { font-size: 1.25rem; font-weight: 700; }
    .ladder { display: flex; margin: .6rem 0 0; padding: .8rem 0 .2rem; list-style: none; overflow-x: auto; }
    li {
      position: relative; flex: 1 1 0; min-width: 4.2rem; display: grid; justify-items: center; gap: .25rem;
      font-size: 1.05rem; font-weight: 700; white-space: nowrap;
    }
    li:not(:first-child)::before {
      content: ''; position: absolute; top: .8rem; right: 50%; width: 100%; height: 4px; background: #6d77b8;
    }
    li.done:not(:first-child)::before, li.current:not(:first-child)::before { background: #ffc72e; }
    .pip {
      position: relative; z-index: 1; display: grid; place-items: center; width: 1.8rem; height: 1.8rem; color: #10143a;
      background: #6d77b8; border: 4px solid #0c1040; transform: rotate(45deg);
    }
    .done .pip { background: #ffc72e; }
    .current .pip { background: #fff; box-shadow: 0 0 0 4px #ffc72e; animation: pulse 1.4s ease-in-out infinite; }
    .trophy .pip { font-size: 1rem; line-height: 1; }
    @keyframes pulse { 50% { box-shadow: 0 0 0 4px #ffc72e, 0 0 22px 8px rgba(255, 199, 46, .75); } }
    @media (prefers-reduced-motion: reduce) { .current .pip { animation: none; } }
  `,
})
export class StageBannerComponent {
  private readonly celebrations = inject(CelebrationService);

  readonly snapshot = input.required<TournamentSnapshot>();

  protected readonly nameOf = nameOf;
  protected readonly stages = computed(() => tournamentStages(this.snapshot()));
  protected readonly current = computed(() => this.stages().find((stage) => stage.state === 'current') ?? null);
  protected readonly podium = computed(() => podiumOf(this.snapshot()));

  protected replay(): void {
    this.celebrations.crown(this.snapshot());
  }
}
