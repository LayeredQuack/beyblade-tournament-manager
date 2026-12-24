import { DOCUMENT } from '@angular/common';
import { inject, Service } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { SocketMessageTypes } from '../generated/socket-message';
import { WebSocketService } from './web-socket.service';

/** Starts afresh after a backup was restored: everything a screen has loaded is out of date. */
@Service()
export class PageReloadService {
  private readonly location = inject(DOCUMENT).location;

  constructor() {
    inject(WebSocketService).messages$.pipe(takeUntilDestroyed()).subscribe((raw) => {
      if (raw.includes(`"type":"${SocketMessageTypes.dataRestored}"`)) this.reload();
    });
  }

  reload(): void {
    this.location.reload();
  }

  open(path: string): void {
    this.location.assign(path);
  }
}
