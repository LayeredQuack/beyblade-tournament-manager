import { DestroyRef, effect, Injectable, inject, signal, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Subject } from 'rxjs';
import { AccessService } from './access.service';
import { CommandResult, failed, SocketCommandService } from './socket-command.service';
import { ConnectionStatus, WebSocketService } from './web-socket.service';
import { validatePlayerName, validateUsername } from '../utils/username-validation';
import {
  CreatePlayerRequestPayload,
  GetPlayersRequestPayload,
  PlayerChangedResponsePayload,
  PlayerListItem,
  PlayersLoadedResponsePayload,
  SocketEnvelope,
  SocketErrorResponsePayload,
  SocketMessageTypes,
  UpdatePlayerRequestPayload,
  SetPlayerDisabledRequestPayload,
} from '../generated/socket-message/index';

export interface UpdatePlayerInput {
  playerId: number;
  displayName: string;
  contactInfo: string;
  profilePictureUrl: string | null;
}

@Injectable({
  providedIn: 'root',
})
export class PlayerService {
  private readonly access = inject(AccessService);
  private readonly ws = inject(WebSocketService);
  private readonly commands = inject(SocketCommandService);
  private readonly destroyRef = inject(DestroyRef);

  private readonly errorSubject = new Subject<string>();
  private readonly updatedSubject = new Subject<PlayerListItem>();
  private readonly createdSubject = new Subject<PlayerListItem>();

  readonly players = signal<PlayerListItem[]>([]);
  readonly totalCount = signal(0);
  private requestedIsDisabled: boolean | null = false;
  readonly connectionStatus = signal<ConnectionStatus>('disconnected');

  /** Problems with loading. A failed save is reported to whoever asked for it instead. */
  readonly errors$ = this.errorSubject.asObservable();
  readonly playerUpdated$ = this.updatedSubject.asObservable();
  readonly playerCreated$ = this.createdSubject.asObservable();

  constructor() {
    this.ws.status$
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((status) => {
        this.connectionStatus.set(status);
        if (status === 'connected') {
          this.requestPlayers(null, this.requestedIsDisabled);
        }
      });

    this.ws.messages$
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((raw) => this.handleSocketMessage(raw));

    // Contact details are only sent to the operator, so ask again when that changes.
    effect(() => {
      this.access.isOperator();
      untracked(() => this.requestPlayers(null, this.requestedIsDisabled));
    });
  }

  connect(): void {
    this.ws.connect();
  }

  requestPlayers(searchText: string | null = null, isDisabled: boolean | null = false): void {
    this.requestedIsDisabled = isDisabled;
    const payload: GetPlayersRequestPayload = {
      searchText: searchText?.trim() ? searchText.trim() : null,
      limit: 1000,
      offset: 0,
      includeRecords: true,
      isDisabled,
    };
    this.sendEnvelope(SocketMessageTypes.getPlayers, payload);
  }

  async updatePlayer(input: UpdatePlayerInput): Promise<CommandResult> {
    if (input.playerId <= 0) {
      return failed('Select a player to update.');
    }

    const displayCheck = validatePlayerName(input.displayName);
    if (!displayCheck.valid) {
      return failed(displayCheck.error ?? 'Please enter a valid display name.');
    }

    const payload: UpdatePlayerRequestPayload = {
      playerId: input.playerId,
      displayName: displayCheck.value,
      profilePictureUrl: input.profilePictureUrl,
      contactInfo: input.contactInfo.trim() || null,
    };
    return this.commands.send(SocketMessageTypes.updatePlayer, payload);
  }

  async setPlayerDisabled(playerId: number, isDisabled: boolean): Promise<CommandResult> {
    if (playerId <= 0) return failed('Select a player to update.');
    const payload: SetPlayerDisabledRequestPayload = { playerId, isDisabled };
    return this.commands.send(SocketMessageTypes.setPlayerDisabled, payload);
  }

  async createPlayer(
    username: string,
    displayName: string,
    profilePictureUrl: string | null = null,
    contactInfo = ''
  ): Promise<CommandResult> {
    const userCheck = validateUsername(username);
    if (!userCheck.valid) {
      return failed(userCheck.error ?? 'Please enter a valid username.');
    }

    const rawDisplay = (displayName ?? '').trim();
    const displayCheck = validatePlayerName(rawDisplay || userCheck.value);
    if (!displayCheck.valid) {
      return failed(displayCheck.error ?? 'Please enter a valid display name.');
    }

    const payload: CreatePlayerRequestPayload = {
      username: userCheck.value,
      displayName: displayCheck.value,
      profilePictureUrl,
      contactInfo: contactInfo.trim() || null,
    };
    return this.commands.send(SocketMessageTypes.createPlayer, payload);
  }

  private sendEnvelope<TPayload>(type: string, payload: TPayload): boolean {
    const envelope: SocketEnvelope<TPayload> = {
      type,
      requestId: null,
      payload,
    };
    return this.ws.sendJson(envelope);
  }

  private handleSocketMessage(raw: string): void {
    try {
      const envelope = JSON.parse(raw) as SocketEnvelope<unknown>;
      if (!envelope || typeof envelope.type !== 'string') {
        return;
      }

      switch (envelope.type) {
        case SocketMessageTypes.playersLoaded: {
          const payload = envelope.payload as PlayersLoadedResponsePayload | undefined;
          const list = Array.isArray(payload?.players) ? payload.players : [];
          this.players.set(list);
          this.totalCount.set(
            typeof payload?.totalCount === 'number' ? payload.totalCount : list.length
          );
          return;
        }

        case SocketMessageTypes.playerUpdated:
        case SocketMessageTypes.playerCreated: {
          const payload = envelope.payload as PlayerChangedResponsePayload | undefined;
          const item = payload?.player;
          if (!item?.player?.id) {
            return;
          }

          const exists = this.players().some((row) => row.player.id === item.player.id);
          if (envelope.type === SocketMessageTypes.playerCreated) {
            this.createdSubject.next(item);
          } else {
            this.updatedSubject.next(item);
          }
          if (item.player.isDisabled !== this.requestedIsDisabled) {
            if (exists) {
              this.players.update((list) => list.filter((row) => row.player.id !== item.player.id));
              this.totalCount.update((count) => Math.max(0, count - 1));
            }
            return;
          }
          this.players.update((list) => {
            const without = list.filter((row) => row.player.id !== item.player.id);
            return [item, ...without];
          });
          if (!exists) {
            this.totalCount.update((count) => count + 1);
          }
          return;
        }

        case SocketMessageTypes.error: {
          if (envelope.requestId) return;
          const err = envelope.payload as SocketErrorResponsePayload | undefined;
          if (err?.message) {
            this.errorSubject.next(err.message);
          }
          return;
        }
      }
    } catch {
      // Ignore non-JSON or malformed messages
    }
  }
}
