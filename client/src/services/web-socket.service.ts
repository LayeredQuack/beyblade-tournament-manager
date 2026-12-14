import { Injectable, OnDestroy } from '@angular/core';
import { BehaviorSubject, Observable, Subject, timer } from 'rxjs';
import { takeUntil } from 'rxjs/operators';

export type ConnectionStatus = 'connecting' | 'connected' | 'disconnected' | 'error';

@Injectable({
  providedIn: 'root'
})
export class WebSocketService implements OnDestroy {
  private socket: WebSocket | null = null;
  private readonly destroy$ = new Subject<void>();
  private readonly messagesSubject = new Subject<string>();
  private readonly statusSubject = new BehaviorSubject<ConnectionStatus>('disconnected');
  private shouldReconnect = false;

  readonly messages$: Observable<string> = this.messagesSubject.asObservable();
  readonly status$: Observable<ConnectionStatus> = this.statusSubject.asObservable();

  private readonly path = '/ws';
  private readonly reconnectDelay = 3000;

  connect(): void {
    if (this.socket && (this.socket.readyState === WebSocket.OPEN || this.socket.readyState === WebSocket.CONNECTING)) {
      return;
    }

    this.shouldReconnect = true;
    const protocol = window.location.protocol === 'https:' ? 'wss:' : 'ws:';
    const url = `${protocol}//${window.location.host}${this.path}`;

    this.statusSubject.next('connecting');
    this.socket = new WebSocket(url);

    this.socket.onopen = () => {
      this.statusSubject.next('connected');
    };

    this.socket.onmessage = (event: MessageEvent) => {
      const data = typeof event.data === 'string' ? event.data : String(event.data);
      this.messagesSubject.next(data);
    };

    this.socket.onerror = () => {
      this.statusSubject.next('error');
    };

    this.socket.onclose = () => {
      this.statusSubject.next('disconnected');
      this.socket = null;

      if (!this.shouldReconnect) {
        return;
      }

      timer(this.reconnectDelay)
        .pipe(takeUntil(this.destroy$))
        .subscribe(() => this.connect());
    };
  }

  send(message: string): void {
    if (this.socket?.readyState === WebSocket.OPEN) {
      this.socket.send(message);
      return;
    }
    console.warn('[WS] Cannot send – socket is not open');
  }

  sendJson(data: unknown): void {
    this.send(JSON.stringify(data));
  }

  disconnect(): void {
    this.shouldReconnect = false;

    if (this.socket) {
      this.socket.onclose = null;
      this.socket.close();
      this.socket = null;
    }

    this.statusSubject.next('disconnected');
  }

  ngOnDestroy(): void {
    this.disconnect();
    this.destroy$.next();
    this.destroy$.complete();
  }
}