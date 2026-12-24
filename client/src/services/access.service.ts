import { DOCUMENT } from '@angular/common';
import { computed, inject, Service, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import {
  AccessStateResponsePayload,
  OperatorLoggedInResponsePayload,
  OperatorLoginRequestPayload,
  SetOperatorPinRequestPayload,
  SocketEnvelope,
  SocketErrorResponsePayload,
  SocketMessageTypes,
} from '../generated/socket-message';
import { CommandResult, SocketCommandService } from './socket-command.service';
import { WebSocketService } from './web-socket.service';

const STORAGE_KEY = 'beyblade-tournament-manager.operator';

interface StoredLogin {
  token: string;
  name: string;
}

/**
 * Whether this browser is the operator's. Players only watch; the server refuses their changes,
 * and this service decides what to show. A login is remembered, so a reload or a dropped
 * connection in the middle of a round does not ask for the PIN again.
 */
@Service()
export class AccessService {
  private readonly ws = inject(WebSocketService);
  private readonly commands = inject(SocketCommandService);
  private readonly storage = inject(DOCUMENT).defaultView?.localStorage;
  private readonly login = signal<StoredLogin | null>(this.load());

  /** Assumed while reconnecting; the server has the last word as soon as it answers. */
  readonly isOperator = computed(() => this.login() !== null);
  readonly operatorName = computed(() => this.login()?.name ?? '');
  readonly token = computed(() => this.login()?.token ?? null);
  readonly isPinSet = signal(true);
  /** This is the computer that runs the server, or the operator. */
  readonly canSetPin = signal(false);

  constructor() {
    this.ws.status$.pipe(takeUntilDestroyed()).subscribe((status) => {
      if (status === 'connected' && this.token()) void this.resume();
    });
    this.ws.messages$.pipe(takeUntilDestroyed()).subscribe((raw) => this.onMessage(raw));
  }

  logIn(pin: string, name: string): Promise<CommandResult> {
    const payload: OperatorLoginRequestPayload = { pin, name };
    return this.enter(SocketMessageTypes.operatorLogin, payload);
  }

  setPin(pin: string, name: string): Promise<CommandResult> {
    const payload: SetOperatorPinRequestPayload = { pin, name };
    return this.enter(SocketMessageTypes.setOperatorPin, payload);
  }

  async logOut(): Promise<void> {
    this.remember(null);
    await this.commands.send(SocketMessageTypes.operatorLogout, {});
  }

  private async enter(type: string, payload: object): Promise<CommandResult> {
    const reply = await this.commands.request<OperatorLoggedInResponsePayload>(type, payload);
    if (!reply.ok) return reply;
    const { token, access } = reply.payload;
    this.remember({ token, name: access.operatorName ?? '' });
    this.apply(access);
    return { ok: true };
  }

  private async resume(): Promise<void> {
    const token = this.token() ?? '';
    const reply = await this.commands.request<AccessStateResponsePayload>(SocketMessageTypes.operatorResume, { token });
    if (!reply.ok) return;
    this.apply(reply.payload);
    // Someone may have logged in here while the answer was on its way.
    if (!reply.payload.isOperator && token && this.token() === token) this.remember(null);
  }

  private onMessage(raw: string): void {
    let message: SocketEnvelope<unknown> | null;
    try {
      message = JSON.parse(raw) as SocketEnvelope<unknown> | null;
    } catch {
      return;
    }

    if (message?.type === SocketMessageTypes.accessState && !message.requestId) {
      this.apply(message.payload as AccessStateResponsePayload);
    } else if (message?.type === SocketMessageTypes.accessChanged) {
      void this.resume();
    } else if (
      message?.type === SocketMessageTypes.error && this.token() &&
      (message.payload as SocketErrorResponsePayload | null)?.code === 'OPERATOR_ONLY'
    ) {
      void this.resume();
    }
  }

  private apply(access: AccessStateResponsePayload): void {
    this.isPinSet.set(access.isPinSet);
    this.canSetPin.set(access.canSetPin);
  }

  private load(): StoredLogin | null {
    try {
      const saved = JSON.parse(this.storage?.getItem(STORAGE_KEY) ?? 'null') as Partial<StoredLogin> | null;
      return saved?.token ? { token: String(saved.token), name: String(saved.name ?? '') } : null;
    } catch {
      return null;
    }
  }

  private remember(login: StoredLogin | null): void {
    this.login.set(login);
    try {
      if (login) this.storage?.setItem(STORAGE_KEY, JSON.stringify(login));
      else this.storage?.removeItem(STORAGE_KEY);
    } catch {
      // The login still lasts until the page is reloaded.
    }
  }
}
