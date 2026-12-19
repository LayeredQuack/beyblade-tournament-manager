import { Component, computed, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { PlayerAvatarComponent } from './player-avatar.component';

export interface PickerPlayer {
  playerId: number;
  username: string;
  displayName: string;
  profilePictureUrl: string | null;
}

@Component({
  selector: 'app-player-picker',
  standalone: true,
  imports: [FormsModule, PlayerAvatarComponent],
  template: `
    <label class="form-label mb-1" [attr.for]="inputId()">{{ label() }}</label>
    <input
      [id]="inputId()"
      type="search"
      class="form-control arena-input"
      [placeholder]="placeholder()"
      autocomplete="off"
      [ngModel]="searchText()"
      (ngModelChange)="searchText.set($event)"
    />

    @if (directoryEmpty()) {
      <p class="text-secondary small mt-2 mb-0">{{ emptyDirectoryHint() }}</p>
    } @else if (filtered().length === 0) {
      <p class="text-secondary small mt-2 mb-0">{{ emptyHint() }}</p>
    } @else {
      <ul class="player-picker-list list-unstyled mb-0 mt-2">
        @for (player of filtered(); track player.playerId) {
          <li>
            <button type="button" class="player-picker-item" (click)="choose(player)">
              <app-player-avatar [url]="player.profilePictureUrl" [name]="player.displayName" />
              <span class="player-picker-copy">
                <span class="fw-semibold">{{ player.displayName }}</span>
                <span class="text-secondary small">{{ player.username }}</span>
              </span>
              <span class="badge text-bg-info text-dark player-picker-add">Add</span>
            </button>
          </li>
        }
      </ul>
    }
  `,
  styles: `
    :host {
      display: block;
    }
    .player-picker-list {
      max-height: 16rem;
      overflow: auto;
      border: 1px solid var(--arena-border);
      border-radius: 0.5rem;
      background: var(--arena-input-bg);
    }
    .player-picker-item {
      width: 100%;
      display: flex;
      align-items: center;
      gap: 0.75rem;
      padding: 0.55rem 0.75rem;
      border: 0;
      background: transparent;
      color: inherit;
      text-align: left;
    }
    .player-picker-item:hover,
    .player-picker-item:focus-visible {
      background: color-mix(in srgb, var(--arena-accent) 10%, transparent);
      outline: none;
    }
    .player-picker-copy {
      display: flex;
      flex-direction: column;
      min-width: 0;
      flex: 1;
    }
    .player-picker-add {
      font-size: 0.72rem;
      font-weight: 800;
      letter-spacing: 0.08em;
      text-transform: uppercase;
      border: 0;
      padding: 0.3rem 0.55rem;
    }
  `
})
export class PlayerPickerComponent {
  readonly players = input.required<PickerPlayer[]>();
  readonly excludedUsernames = input<readonly string[]>([]);
  readonly label = input('Add registered blader');
  readonly placeholder = input('Search username or display name');
  readonly emptyHint = input('No matching bladers.');
  readonly emptyDirectoryHint = input('No registered bladers yet.');
  readonly inputId = input('playerPickerSearch');
  readonly limit = input(8);

  readonly selected = output<PickerPlayer>();

  protected readonly searchText = signal('');

  protected readonly directoryEmpty = computed(() => this.players().length === 0);

  protected readonly filtered = computed<PickerPlayer[]>(() => {
    const query = this.searchText().trim().toLowerCase();
    const excluded = new Set(this.excludedUsernames().map((name) => name.toLowerCase()));
    const matches = this.players().filter((player) => {
      if (excluded.has(player.username.toLowerCase())) {
        return false;
      }
      if (!query) {
        return true;
      }
      return (
        player.username.toLowerCase().includes(query) ||
        player.displayName.toLowerCase().includes(query)
      );
    });
    return matches.slice(0, this.limit());
  });

  protected choose(player: PickerPlayer): void {
    this.selected.emit(player);
    this.searchText.set('');
  }
}
