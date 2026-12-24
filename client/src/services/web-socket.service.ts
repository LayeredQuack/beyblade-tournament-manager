import { Injectable, OnDestroy } from '@angular/core';
import { BehaviorSubject, Observable, Subject } from 'rxjs';

export type ConnectionStatus = 'connecting' | 'connected' | 'disconnected' | 'error';

@Injectable({
  providedIn: 'root'
})
export class WebSocketService implements OnDestroy {
  private socket: WebSocket | null = null;
  private readonly messagesSubject = new Subject<string>();
  private readonly statusSubject = new BehaviorSubject<ConnectionStatus>('disconnected');
  private shouldReconnect = false;
  private reconnectTimer: ReturnType<typeof setTimeout> | null = null;

  readonly messages$: Observable<string> = this.messagesSubject.asObservable();
  readonly status$: Observable<ConnectionStatus> = this.statusSubject.asObservable();

  private readonly path = '/ws';
  private readonly reconnectDelay = 1500;

  /** Reconnect right away when a laptop wakes up or Wi-Fi returns, instead of waiting for the timer. */
  private readonly wake = () => {
    if (this.shouldReconnect && document.visibilityState === 'visible') {
      this.connect();
    }
  };

  constructor() {
    window.addEventListener('online', this.wake);
    document.addEventListener('visibilitychange', this.wake);
  }

  connect(): void {
    if (this.socket && (this.socket.readyState === WebSocket.OPEN || this.socket.readyState === WebSocket.CONNECTING)) {
      return;
    }

    this.shouldReconnect = true;
    this.clearReconnectTimer();
    const protocol = window.location.protocol === 'https:' ? 'wss:' : 'ws:';
    const socket = new WebSocket(`${protocol}//${window.location.host}${this.path}`);

    this.socket = socket;
    this.statusSubject.next('connecting');

    // Handlers ignore events from a socket that has already been replaced.
    socket.onopen = () => {
      if (this.socket === socket) this.statusSubject.next('connected');
    };

    socket.onmessage = (event: MessageEvent) => {
      if (this.socket !== socket) return;
      this.messagesSubject.next(typeof event.data === 'string' ? event.data : String(event.data));
    };

    socket.onerror = () => {
      if (this.socket === socket) this.statusSubject.next('error');
    };

    socket.onclose = () => {
      if (this.socket !== socket) return;
      this.socket = null;
      this.statusSubject.next('disconnected');
      if (this.shouldReconnect) {
        this.reconnectTimer = setTimeout(() => this.connect(), this.reconnectDelay);
      }
    };
  }

  /** Replaces a connection that looks open but has stopped answering. */
  restart(): void {
    const stale = this.socket;
    this.socket = null;
    stale?.close();
    this.statusSubject.next('disconnected');
    this.connect();
  }

  /** Returns false when the message could not be sent, so callers never report a false success. */
  send(message: string): boolean {
    if (this.socket?.readyState === WebSocket.OPEN) {
      this.socket.send(message);
      return true;
    }
    return false;
  }

  sendJson(data: unknown): boolean {
    return this.send(JSON.stringify(data));
  }

  disconnect(): void {
    this.shouldReconnect = false;
    this.clearReconnectTimer();
    const socket = this.socket;
    this.socket = null;
    socket?.close();
    this.statusSubject.next('disconnected');
  }

  ngOnDestroy(): void {
    window.removeEventListener('online', this.wake);
    document.removeEventListener('visibilitychange', this.wake);
    this.disconnect();
  }

  private clearReconnectTimer(): void {
    if (this.reconnectTimer) {
      clearTimeout(this.reconnectTimer);
      this.reconnectTimer = null;
    }
  }
}
