import { inject, Service } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { SocketEnvelope, SocketErrorResponsePayload, SocketMessageTypes } from '../generated/socket-message';
import { WebSocketService } from './web-socket.service';

/** How a save ended. The message is written for the operator. */
export type CommandResult = { ok: true } | { ok: false; message: string };

/** Like {@link CommandResult}, for questions whose answer matters. */
export type Reply<TPayload> = { ok: true; payload: TPayload } | { ok: false; message: string };

export const failed = (message: string): { ok: false; message: string } => ({ ok: false, message });

const REPLY_TIMEOUT_MS = 8000;

/**
 * Sends changes that must not be lost silently. Each one gets its own request ID, so whoever
 * asked learns whether that exact save worked, even when several are in flight.
 */
@Service()
export class SocketCommandService {
  private readonly ws = inject(WebSocketService);
  private readonly pending = new Map<string, (reply: Reply<unknown>) => void>();

  constructor() {
    this.ws.status$.pipe(takeUntilDestroyed()).subscribe((status) => {
      if (status === 'connected') return;
      for (const settle of [...this.pending.values()]) {
        settle(failed('Connection lost while saving. Check the result once the app reconnects.'));
      }
    });
    this.ws.messages$.pipe(takeUntilDestroyed()).subscribe((raw) => this.onMessage(raw));
  }

  async send(type: string, payload: object): Promise<CommandResult> {
    const reply = await this.request(type, payload);
    return reply.ok ? { ok: true } : reply;
  }

  /** Never rejects: being offline or unanswered is reported like any other failed save. */
  request<TReply = unknown>(type: string, payload: object): Promise<Reply<TReply>> {
    const requestId = newRequestId();
    const envelope: SocketEnvelope<object> = { type, requestId, payload };
    if (!this.ws.sendJson(envelope)) {
      return Promise.resolve(
        failed('Not connected to the tournament server, so nothing was saved. Try again once reconnected.'),
      );
    }

    return new Promise((resolve) => {
      const settle = (result: Reply<unknown>) => {
        clearTimeout(timer);
        this.pending.delete(requestId);
        resolve(result as Reply<TReply>);
      };
      const timer = setTimeout(() => {
        settle(failed('The server did not answer. Reconnecting — check the result before saving again.'));
        this.ws.restart();
      }, REPLY_TIMEOUT_MS);
      this.pending.set(requestId, settle);
    });
  }

  private onMessage(raw: string): void {
    let reply: SocketEnvelope<unknown> | null;
    try {
      reply = JSON.parse(raw) as SocketEnvelope<unknown> | null;
    } catch {
      return;
    }

    const settle = reply?.requestId ? this.pending.get(reply.requestId) : undefined;
    if (!reply || !settle) return;
    if (reply.type === SocketMessageTypes.error) {
      const error = reply.payload as SocketErrorResponsePayload | null;
      settle(failed(error?.message || 'The server could not save this change.'));
    } else {
      settle({ ok: true, payload: reply.payload });
    }
  }
}

/** crypto.randomUUID() is missing when the app is opened over plain http from another device. */
function newRequestId(): string {
  const bytes = crypto.getRandomValues(new Uint8Array(16));
  bytes[6] = (bytes[6] & 0x0f) | 0x40;
  bytes[8] = (bytes[8] & 0x3f) | 0x80;
  const hex = Array.from(bytes, (byte) => byte.toString(16).padStart(2, '0')).join('');
  return hex.replace(/^(.{8})(.{4})(.{4})(.{4})(.{12})$/, '$1-$2-$3-$4-$5');
}
