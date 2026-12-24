import { Component, computed, inject, OnInit, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { PlayerRecord } from '../../../generated/socket-message';
import { PlayerService } from '../../../services/player-service';
import { PlayerAvatarComponent } from '../../shared/player-avatar.component';

export const winRate = (wins: number, losses: number): string =>
  wins + losses === 0 ? '—' : `${Math.round((100 * wins) / (wins + losses))}%`;

/** Every active blader with their career in one line. */
@Component({
  selector: 'app-bladers',
  imports: [RouterLink, PlayerAvatarComponent],
  template: `
    <header>
      <h1>Bladers</h1>
      <label>
        <span class="visually-hidden">Search bladers</span>
        <input type="search" class="form-control arena-input" placeholder="Search by name" autocomplete="off"
          [value]="search()" (input)="search.set($any($event.target).value)" />
      </label>
    </header>
    <ul>
      @for (item of shown(); track item.player.id) {
        <li>
          <a [routerLink]="['/bladers', item.player.id]">
            <app-player-avatar [url]="item.player.profilePictureUrl" [name]="item.player.displayName" size="lg" aria-hidden="true" />
            <span>
              <strong>{{ item.player.displayName }}</strong>
              @if (item.record.tournamentsWon > 0) {
                <em>{{ item.record.tournamentsWon }} {{ item.record.tournamentsWon === 1 ? 'title' : 'titles' }}</em>
              }
              <span class="record">{{ item.record.matchWins }}–{{ item.record.matchLosses }}, {{ rate(item.record) }} won</span>
            </span>
          </a>
        </li>
      } @empty {
        <li class="none">{{ search() ? 'Nobody by that name.' : 'No bladers are registered yet.' }}</li>
      }
    </ul>
  `,
  styles: `
    header { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 1rem; margin-bottom: 1.3rem; }
    h1 { margin: 0; color: var(--arena-text-bright); font-family: var(--arena-display); font-size: 1.9rem; }
    ul { display: grid; grid-template-columns: repeat(auto-fill, minmax(min(100%, 19rem), 1fr)); gap: 1rem; margin: 0; padding: 0; list-style: none; }
    a {
      display: flex; align-items: center; gap: .9rem; height: 100%; padding: .8rem 1rem; color: var(--arena-text); text-decoration: none;
      background: var(--arena-surface); border: var(--arena-card-border); box-shadow: var(--arena-card-shadow);
    }
    a:hover { border-color: #ffc72e; }
    a:focus-visible { outline: 3px solid var(--arena-focus); outline-offset: 2px; }
    a > span { min-width: 0; line-height: 1.2; }
    strong { display: block; color: var(--arena-text-bright); font-size: 1.35rem; overflow-wrap: anywhere; }
    em { display: block; color: var(--arena-gold-text); font-style: normal; font-weight: 800; }
    .record { color: var(--arena-muted); }
    .none { grid-column: 1 / -1; }
  `,
})
export class BladersComponent implements OnInit {
  private readonly playerService = inject(PlayerService);

  protected readonly search = signal('');
  protected readonly shown = computed(() => {
    const words = this.search().trim().toLowerCase();
    return this.playerService.players()
      .filter(({ player }) => !player.isDisabled &&
        (player.displayName.toLowerCase().includes(words) || player.username.toLowerCase().includes(words)))
      .sort((a, b) =>
        b.record.tournamentsWon - a.record.tournamentsWon || b.record.matchWins - a.record.matchWins ||
        a.player.displayName.localeCompare(b.player.displayName));
  });

  ngOnInit(): void {
    this.playerService.connect();
    this.playerService.requestPlayers();
  }

  protected rate(record: PlayerRecord): string {
    return winRate(record.matchWins, record.matchLosses);
  }
}
