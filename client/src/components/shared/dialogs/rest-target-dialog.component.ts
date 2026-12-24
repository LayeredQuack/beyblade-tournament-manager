import { Component, inject, output, signal, viewChild } from '@angular/core';
import { RestTargetSettingsService } from '../../../services/rest-target-settings.service';
import { DialogComponent } from './dialog.component';

/** Where results are sent when QuackStudio runs the event. */
@Component({
  selector: 'app-rest-target-dialog',
  imports: [DialogComponent],
  template: `
    <app-dialog heading="QuackStudio target" (closed)="closed.emit()">
      <form (submit)="save($event)">
        <p>The QuackStudio server that receives round winners and available matchups.</p>
        <div class="row-inputs">
          <div>
            <label for="rest-target-ip">Address</label>
            <input id="rest-target-ip" class="form-control arena-input" type="text" autocomplete="off" spellcheck="false"
              placeholder="localhost" [value]="ip()" (input)="ip.set($any($event.target).value)" />
          </div>
          <div>
            <label for="rest-target-port">Port</label>
            <input id="rest-target-port" class="form-control arena-input" type="number" inputmode="numeric" min="1" max="65535"
              [value]="port()" (input)="port.set($any($event.target).value)" />
          </div>
        </div>
        @if (error()) { <p class="problem" role="alert">{{ error() }}</p> }
        <button type="submit" class="btn btn-primary w-100">Save</button>
      </form>
    </app-dialog>
  `,
  styles: `
    .row-inputs { display: grid; grid-template-columns: minmax(0, 1fr) 7rem; gap: .8rem; margin-bottom: .9rem; }
    label { font-weight: 700; }
    .problem { padding: .5rem .8rem; color: #fff; background: #b3172a; font-weight: 700; }
  `,
})
export class RestTargetDialogComponent {
  private readonly settings = inject(RestTargetSettingsService);

  readonly saved = output<void>();
  readonly closed = output<void>();

  protected readonly ip = signal(this.settings.ip());
  protected readonly port = signal(String(this.settings.port()));
  protected readonly error = signal('');
  private readonly dialog = viewChild.required(DialogComponent);

  protected save(event: Event): void {
    event.preventDefault();
    try {
      this.settings.save(this.ip(), this.port());
      this.saved.emit();
      this.dialog().close();
    } catch (error) {
      this.error.set(error instanceof Error ? error.message : 'Could not save the target.');
    }
  }
}
