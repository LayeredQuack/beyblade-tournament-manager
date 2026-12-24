import { Component, computed, inject, linkedSignal, output } from '@angular/core';
import { ServerInfoService } from '../../../services/server-info.service';
import { QrCodeComponent } from '../qr-code.component';
import { DialogComponent } from './dialog.component';

/** Shows players how to follow the event on their own phone. */
@Component({
  selector: 'app-join-dialog',
  imports: [DialogComponent, QrCodeComponent],
  template: `
    <app-dialog heading="Follow along on your phone" (closed)="closed.emit()">
      @if (url(); as address) {
        <p>Join the same Wi-Fi, then scan this or open <strong>{{ address }}</strong></p>
        <app-qr-code [value]="address" />
        @if (others().length > 0) {
          <p class="mt-3 mb-1">This computer has several addresses. If a phone cannot connect, try another:</p>
          @for (other of others(); track other) {
            <button type="button" class="btn btn-outline-secondary btn-sm me-2" (click)="url.set(other)">{{ other }}</button>
          }
        }
      } @else {
        <p class="mb-0">This computer is not connected to a network, so phones cannot reach it yet.</p>
      }
    </app-dialog>
  `,
  styles: `
    app-qr-code { max-width: 20rem; margin: 0 auto; }
    strong { color: var(--arena-text-bright); overflow-wrap: anywhere; }
  `,
})
export class JoinDialogComponent {
  private readonly server = inject(ServerInfoService);

  readonly closed = output<void>();

  protected readonly url = linkedSignal(() => this.server.joinUrls()[0] ?? '');
  protected readonly others = computed(() => this.server.joinUrls().filter((url) => url !== this.url()));
}
