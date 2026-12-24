import { Component, input } from '@angular/core';
import { TournamentStanding } from '../../../generated/socket-message';
import { PlayerAvatarComponent } from '../../shared/player-avatar.component';

@Component({
  selector: 'app-standings-table',
  imports: [PlayerAvatarComponent],
  template: `
    <section class="panel" aria-labelledby="standings-title">
      <h3 id="standings-title">Standings</h3>
      <table>
        <thead>
          <tr>
            <th scope="col">#</th><th scope="col">Blader</th>
            <th scope="col" class="num">W–L</th>
            <th scope="col" class="num"><abbr title="Points scored">Pts</abbr></th>
            <th scope="col" class="num"><abbr title="Point difference">+/–</abbr></th>
          </tr>
        </thead>
        <tbody>
          @for (entry of standings(); track entry.player.entryId; let i = $index) {
            <tr [class.out]="entry.player.isEliminated || entry.player.isDropped"
              [class.cut-line]="cutSize() > 0 && i + 1 === cutSize() && i + 1 < standings().length">
              <td class="rank" [class.podium]="i < 3">{{ i + 1 }}</td>
              <td>
                <div class="blader">
                  <app-player-avatar [url]="entry.player.profilePictureUrl" [name]="entry.player.displayName" />
                  <div>
                    <div class="name">{{ entry.player.displayName || entry.player.username }}</div>
                    @if (entry.player.isDropped) { <div class="note">Dropped</div> }
                    @else if (entry.player.isEliminated) { <div class="note">Eliminated</div> }
                  </div>
                </div>
              </td>
              <td class="num">{{ entry.wins }}–{{ entry.losses }}</td>
              <td class="num">{{ entry.pointsGiven }}</td>
              <td class="num">{{ entry.pointDifferential > 0 ? '+' : '' }}{{ entry.pointDifferential }}</td>
            </tr>
          } @empty {
            <tr><td colspan="5" class="note">Standings appear once the event starts.</td></tr>
          }
        </tbody>
      </table>
      @if (cutSize() > 0 && cutSize() < standings().length) {
        <p class="note foot">Top {{ cutSize() }} above the gold line advance.</p>
      }
    </section>
  `,
  styles: `
    .panel { background: var(--arena-surface); border: var(--arena-card-border); box-shadow: var(--arena-card-shadow); }
    h3 { margin: 0; padding: .8rem 1rem .5rem; font-family: var(--arena-display); font-size: 1.35rem; color: var(--arena-text-bright); }
    table { width: 100%; font-size: 1.1rem; }
    th { padding: .25rem .5rem; color: var(--arena-muted); font-size: 1rem; }
    abbr { text-decoration: none; }
    td { padding: .4rem .5rem; border-top: 1px solid var(--arena-border); }
    th:first-child, td:first-child { padding-left: 1rem; }
    th:last-child, td:last-child { padding-right: 1rem; }
    .num { text-align: right; font-variant-numeric: tabular-nums; white-space: nowrap; }
    .rank { font-family: var(--arena-display); color: var(--arena-muted); }
    .rank.podium { color: var(--arena-gold-text); font-size: 1.25rem; }
    .blader { display: flex; align-items: center; gap: .6rem; }
    .name { font-weight: 700; color: var(--arena-text-bright); overflow-wrap: anywhere; line-height: 1.15; }
    .note { color: var(--arena-muted); font-size: 1rem; line-height: 1.1; }
    .foot { margin: 0; padding: .6rem 1rem; border-top: 1px solid var(--arena-border); }
    .out .name, .out .num { color: var(--arena-muted); font-weight: 500; }
    .cut-line td { border-bottom: 3px solid var(--arena-accent-warm); }
  `,
})
export class StandingsTableComponent {
  readonly standings = input.required<TournamentStanding[]>();
  /** Draws the qualifying line under this rank; 0 hides it. */
  readonly cutSize = input(0);
}
