import { Component, computed, inject, OnInit, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { NgbAlertModule } from '@ng-bootstrap/ng-bootstrap';
import { PlayerListItem } from '../../../generated/socket-message';
import { PlayerService } from '../../../services/player-service';
import { CommandResult } from '../../../services/socket-command.service';
import {
  PlayerCreateFormComponent,
  PlayerCreateSubmit,
} from './player-create-form.component';
import {
  PlayerDisplayNameSaveEvent,
  PlayerRowComponent,
} from './player-row.component/player-row.component';

export type PlayerSortKey =
  | 'id'
  | 'username'
  | 'displayName'
  | 'createdAt'
  | 'tournamentsPlayed'
  | 'tournamentsWon'
  | 'matchWins'
  | 'matchLosses'
  | 'byes'
  | 'pointsGiven'
  | 'pointsReceived';

export type SortDirection = 'asc' | 'desc';

@Component({
  selector: 'app-manage-players',
  standalone: true,
  imports: [FormsModule, NgbAlertModule, PlayerRowComponent, PlayerCreateFormComponent],
  templateUrl: './manage-players.component.html',
  styleUrl: './manage-players.component.less'
})
export class ManagePlayersComponent implements OnInit {
  private readonly playerService = inject(PlayerService);

  protected readonly searchText = signal('');
  protected readonly sortKey = signal<PlayerSortKey>('username');
  protected readonly sortDir = signal<SortDirection>('asc');
  protected readonly showInactive = signal(false);

  protected readonly players = this.playerService.players;
  protected readonly totalCount = this.playerService.totalCount;
  protected readonly errorMessage = signal<string | null>(null);
  protected readonly toastMessage = signal<string | null>(null);
  private toastTimer: ReturnType<typeof setTimeout> | null = null;
  protected readonly statusMessage = signal<string | null>(null);

  protected readonly isConnected = computed(
    () => this.playerService.connectionStatus() === 'connected'
  );

  protected readonly filteredPlayers = computed<PlayerListItem[]>(() => {
    const query = this.searchText().trim().toLowerCase();
    const key = this.sortKey();
    const dir = this.sortDir() === 'asc' ? 1 : -1;

    const rows = this.players().filter((row) => {
      if (!query) {
        return true;
      }
      return (
        row.player.username.toLowerCase().includes(query) ||
        row.player.displayName.toLowerCase().includes(query)
      );
    });

    return [...rows].sort((a, b) => comparePlayers(a, b, key) * dir);
  });

  constructor() {
    this.playerService.errors$
      .pipe(takeUntilDestroyed())
      .subscribe((message) => {
        this.statusMessage.set(null);
        this.errorMessage.set(message);
      });

    this.playerService.playerUpdated$
      .pipe(takeUntilDestroyed())
      .subscribe((item) => {
        this.errorMessage.set(null);
        this.statusMessage.set(item.player.isDisabled ? `${item.player.displayName} is now inactive.` : `Updated ${item.player.displayName}.`);
      });

    this.playerService.playerCreated$
      .pipe(takeUntilDestroyed())
      .subscribe((item) => {
        this.errorMessage.set(null);
        this.statusMessage.set(`Registered ${item.player.displayName} (@${item.player.username}).`);
      });
  }

  ngOnInit(): void {
    this.playerService.connect();
    if (this.isConnected()) {
      this.playerService.requestPlayers(null, this.showInactive());
    }
  }

  private showErrorToast(message: string): void {
    this.toastMessage.set(message);
    if (this.toastTimer) clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => {
      this.toastMessage.set(null);
      this.toastTimer = null;
    }, 5000);
  }

  protected toggleSort(key: PlayerSortKey): void {
    if (this.sortKey() === key) {
      this.sortDir.update((current) => (current === 'asc' ? 'desc' : 'asc'));
      return;
    }
    this.sortKey.set(key);
    this.sortDir.set(key === 'username' || key === 'displayName' ? 'asc' : 'desc');
  }

  protected ariaSort(key: PlayerSortKey): 'ascending' | 'descending' | 'none' {
    if (this.sortKey() !== key) {
      return 'none';
    }
    return this.sortDir() === 'asc' ? 'ascending' : 'descending';
  }

  protected setPlayerView(showInactive: boolean): void {
    this.showInactive.set(showInactive);
    this.searchText.set('');
    this.playerService.requestPlayers(null, showInactive);
  }

  protected async togglePlayerStatus(row: PlayerListItem): Promise<void> {
    const nextDisabled = !row.player.isDisabled;
    this.statusMessage.set(`${nextDisabled ? 'Deactivating' : 'Reactivating'} ${row.player.displayName}…`);
    this.reportFailure(await this.playerService.setPlayerDisabled(row.player.id, nextDisabled));
  }

  protected async onCreatePlayer(event: PlayerCreateSubmit): Promise<void> {
    this.statusMessage.set('Creating blader…');
    const result = await this.playerService.createPlayer(
      event.username,
      event.displayName,
      event.profilePictureUrl,
      event.contactInfo
    );
    if (result.ok) return;

    this.statusMessage.set(null);
    const isTakenUsername = /already registered|already exists|username.*taken/i.test(result.message);
    this.showErrorToast(`UNABLE TO CREATE BLADER\n${isTakenUsername ? 'username taken' : result.message}`);
  }

  protected async onSavePlayer(event: PlayerDisplayNameSaveEvent): Promise<void> {
    this.statusMessage.set('Saving player…');
    this.reportFailure(await this.playerService.updatePlayer(event));
  }

  /** Success is announced when the updated player arrives. */
  private reportFailure(result: CommandResult): void {
    if (result.ok) return;
    this.statusMessage.set(null);
    this.errorMessage.set(result.message);
  }

  protected onCancelEdit(): void {
    this.statusMessage.set('Edit cancelled.');
  }
}

function comparePlayers(a: PlayerListItem, b: PlayerListItem, key: PlayerSortKey): number {
  switch (key) {
    case 'id':
      return a.player.id - b.player.id;
    case 'username':
      return a.player.username.localeCompare(b.player.username, undefined, { sensitivity: 'base' });
    case 'displayName':
      return a.player.displayName.localeCompare(b.player.displayName, undefined, {
        sensitivity: 'base',
      });
    case 'createdAt':
      return a.player.createdAt.localeCompare(b.player.createdAt);
    case 'tournamentsPlayed':
      return a.record.tournamentsPlayed - b.record.tournamentsPlayed;
    case 'tournamentsWon':
      return a.record.tournamentsWon - b.record.tournamentsWon;
    case 'matchWins':
      return a.record.matchWins - b.record.matchWins;
    case 'matchLosses':
      return a.record.matchLosses - b.record.matchLosses;
    case 'byes':
      return a.record.byes - b.record.byes;
    case 'pointsGiven':
      return a.record.pointsGiven - b.record.pointsGiven;
    case 'pointsReceived':
      return a.record.pointsReceived - b.record.pointsReceived;
    default:
      return 0;
  }
}
