import { BehaviorSubject, Subject } from 'rxjs';
import { SocketEnvelope } from '../generated/socket-message';
import { ConnectionStatus, WebSocketService } from '../services/web-socket.service';

type Answer = { type: string; payload: unknown };

/** Stands in for the WebSocket. Tests decide how each request is answered. */
export class FakeServer {
  readonly messages$ = new Subject<string>();
  readonly status$ = new BehaviorSubject<ConnectionStatus>('disconnected');
  readonly sent: SocketEnvelope<any>[] = [];
  readonly answers = new Map<string, (payload: any) => Answer>();

  readonly provider = { provide: WebSocketService, useValue: this };

  connect(): void {}
  restart(): void {}

  sendJson(envelope: SocketEnvelope<unknown>): boolean {
    if (this.status$.value !== 'connected') return false;
    this.sent.push(envelope);
    const answer = this.answers.get(envelope.type);
    if (answer) queueMicrotask(() => this.push(answer(envelope.payload), envelope.requestId));
    return true;
  }

  push(message: Answer, requestId: string | null = null): void {
    this.messages$.next(JSON.stringify({ ...message, requestId }));
  }

  requests(type: string): SocketEnvelope<any>[] {
    return this.sent.filter((envelope) => envelope.type === type);
  }
}

/** Lets answers arrive and promises settle. */
export const settle = () => new Promise<void>((resolve) => setTimeout(resolve));
