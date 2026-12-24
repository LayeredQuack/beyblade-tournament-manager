import { Component, computed, effect, input, signal } from '@angular/core';

@Component({
  selector: 'app-player-avatar',
  standalone: true,
  template: `
    @if (src() && !failed()) {
      <img
        class="player-avatar"
        [class.player-avatar-lg]="size() === 'lg'"
        [class.player-avatar-xl]="size() === 'xl'"
        [src]="src()"
        [alt]="alt()"
        (error)="failed.set(true)"
      />
    } @else {
      <span
        class="player-avatar player-avatar-fallback"
        [class.player-avatar-lg]="size() === 'lg'"
        [class.player-avatar-xl]="size() === 'xl'"
        role="img"
        [attr.aria-label]="alt()"
      >{{ initials() }}</span>
    }
  `,
  styles: `
    :host {
      display: inline-flex;
      flex-shrink: 0;
    }
    .player-avatar {
      width: 2.25rem;
      height: 2.25rem;
      border-radius: 50%;
      object-fit: cover;
      background: var(--arena-surface-2);
      border: 1px solid var(--arena-input-border);
    }
    .player-avatar-lg {
      width: 4.5rem;
      height: 4.5rem;
    }
    .player-avatar-xl {
      width: var(--avatar-size, 9rem);
      height: var(--avatar-size, 9rem);
      border: 0;
    }
    .player-avatar-xl.player-avatar-fallback {
      color: #14163a;
      background: #ffe9ad;
      font-size: calc(var(--avatar-size, 9rem) * 0.4);
    }
    .player-avatar-fallback {
      display: inline-flex;
      align-items: center;
      justify-content: center;
      font-weight: 800;
      font-size: 0.72rem;
      letter-spacing: 0.04em;
      color: var(--arena-accent);
      text-transform: uppercase;
    }
    .player-avatar-lg.player-avatar-fallback {
      font-size: 1.15rem;
    }
  `
})
export class PlayerAvatarComponent {
  readonly url = input<string | null>(null);
  readonly name = input('');
  readonly size = input<'sm' | 'lg' | 'xl'>('sm');

  protected readonly failed = signal(false);
  protected readonly src = computed(() => {
    const value = (this.url() ?? '').trim();
    return value.length ? value : null;
  });

  constructor() {
    effect(() => {
      this.url();
      this.failed.set(false);
    });
  }
  protected readonly alt = computed(() => this.name() || 'Player');
  protected readonly initials = computed(() => {
    const raw = this.name().trim();
    if (!raw) {
      return '?';
    }
    const parts = raw.split(/\s+/).filter(Boolean);
    if (parts.length === 1) {
      return parts[0].slice(0, 2).toUpperCase();
    }
    return (parts[0][0] + parts[parts.length - 1][0]).toUpperCase();
  });
}
