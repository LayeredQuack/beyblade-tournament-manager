import { DOCUMENT } from '@angular/common';
import { computed, inject, Service, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ServerVersionResponsePayload, SocketEnvelope, SocketMessageTypes } from '../generated/socket-message';
import { WebSocketService } from './web-socket.service';

/** What the server says about itself, and the address other devices can use to reach it. */
@Service()
export class ServerInfoService {
  private readonly location = inject(DOCUMENT).location;
  private readonly networkUrls = signal<string[]>([]);

  readonly version = signal('Connecting…');

  /** Most likely first. "localhost" only means something on this computer, so it is never offered. */
  readonly joinUrls = computed(() =>
    /^(localhost|127\.|\[::1\])/.test(this.location.hostname) ? this.networkUrls() : [this.location.origin],
  );

  constructor() {
    inject(WebSocketService).messages$.pipe(takeUntilDestroyed()).subscribe((raw) => {
      try {
        const message = JSON.parse(raw) as SocketEnvelope<Partial<ServerVersionResponsePayload>>;
        if (message.type !== SocketMessageTypes.serverVersion) return;
        if (message.payload.version) this.version.set(message.payload.version);
        if (Array.isArray(message.payload.joinUrls)) this.networkUrls.set(message.payload.joinUrls);
      } catch {
        // Not a message for this service.
      }
    });
  }
}
