import { Component, computed, inject, input, linkedSignal, output, signal, viewChild } from '@angular/core';
import { form, FormField, maxLength, pattern, required } from '@angular/forms/signals';
import { AccessService } from '../../../services/access.service';
import { DialogComponent } from './dialog.component';

export type OperatorDialogMode = 'login' | 'set-pin';

/** Logs in with the PIN, or chooses a new one. */
@Component({
  selector: 'app-operator-dialog',
  imports: [DialogComponent, FormField],
  template: `
    <app-dialog [heading]="heading()" (closed)="closed.emit()">
      <form (submit)="submit($event)">
        <p>
          @if (current() === 'login') {
            Logging in opens score entry, tournament setup, the change log and backups on this device.
          } @else if (access.isPinSet()) {
            Everyone who is logged in with the old PIN is logged out.
          } @else {
            Players can watch without a PIN. Changing anything needs it.
          }
        </p>
        <label for="operator-pin">{{ current() === 'login' ? 'PIN' : 'New PIN (4 to 12 digits)' }}</label>
        <input id="operator-pin" class="form-control arena-input pin" type="password" inputmode="numeric"
          [attr.autocomplete]="current() === 'login' ? 'current-password' : 'new-password'" autofocus
          [attr.aria-describedby]="problem() ? 'operator-problem' : null" [formField]="fields.pin" />
        <label for="operator-name">Your name <span>(optional, shown in the change log)</span></label>
        <input id="operator-name" class="form-control arena-input" type="text" autocomplete="nickname"
          [formField]="fields.name" />
        @if (problem(); as message) { <p id="operator-problem" class="problem" role="alert">{{ message }}</p> }
        <button type="submit" class="btn btn-primary w-100" [disabled]="busy()">
          {{ busy() ? 'One moment…' : current() === 'login' ? 'Log in' : 'Save PIN and log in' }}
        </button>
      </form>
      @if (current() === 'login' && access.canSetPin()) {
        <button type="button" class="btn btn-link px-0 mt-2" (click)="chooseNewPin()">Forgot the PIN? Set a new one</button>
      }
    </app-dialog>
  `,
  styles: `
    p { margin: 0 0 .9rem; }
    label { display: block; margin-bottom: .25rem; font-weight: 700; }
    label span { color: var(--arena-muted); font-weight: 500; }
    input { margin-bottom: .9rem; font-size: 1.2rem; }
    .pin { font-size: 1.8rem; letter-spacing: .3em; }
    .problem { padding: .5rem .8rem; color: #fff; background: #b3172a; font-weight: 700; }
    .btn-link { color: var(--arena-accent); }
  `,
})
export class OperatorDialogComponent {
  protected readonly access = inject(AccessService);

  readonly mode = input<OperatorDialogMode>('login');
  readonly loggedIn = output<void>();
  readonly closed = output<void>();

  protected readonly current = linkedSignal(() => this.mode());
  protected readonly heading = computed(() =>
    this.current() === 'login' ? 'Operator login' : this.access.isPinSet() ? 'Change the PIN' : 'Set the operator PIN',
  );
  protected readonly busy = signal(false);
  protected readonly problem = signal('');

  private readonly model = signal({ pin: '', name: this.access.operatorName() });
  protected readonly fields = form(this.model, (path) => {
    required(path.pin, { message: 'Enter the PIN.' });
    maxLength(path.pin, 12, { message: 'The PIN is 4 to 12 digits.' });
    maxLength(path.name, 32, { message: 'The name can have 32 characters.' });
    pattern(path.pin, /^\d{4,12}$/, { message: 'The PIN is 4 to 12 digits.' });
  });

  private readonly dialog = viewChild.required(DialogComponent);

  protected chooseNewPin(): void {
    this.current.set('set-pin');
    this.problem.set('');
    this.model.update((value) => ({ ...value, pin: '' }));
  }

  protected async submit(event: Event): Promise<void> {
    event.preventDefault();
    if (this.busy()) return;
    const invalid = [...this.fields.pin().errors(), ...this.fields.name().errors()][0];
    this.problem.set(invalid ? (invalid.message ?? 'Check the PIN and the name.') : '');
    if (invalid) return;

    this.busy.set(true);
    const { pin, name } = this.model();
    const result = await (this.current() === 'login' ? this.access.logIn(pin, name) : this.access.setPin(pin, name));
    this.busy.set(false);
    if (!result.ok) {
      this.problem.set(result.message);
      return;
    }
    this.loggedIn.emit();
    this.dialog().close();
  }
}
