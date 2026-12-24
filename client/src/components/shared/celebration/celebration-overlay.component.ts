import { Component, computed, effect, ElementRef, inject, viewChild } from '@angular/core';
import { CelebrationService, CHAMPION_REVEAL_SECONDS } from '../../../services/celebration.service';
import { nameOf } from '../../../utils/celebrations';
import { PlayerAvatarComponent } from '../player-avatar.component';
import { ConfettiComponent } from './confetti.component';

/**
 * Full-screen celebrations. Banners never take clicks, so the operator can keep working
 * underneath, and any click clears them. Only the champion ceremony waits to be closed.
 */
@Component({
  selector: 'app-celebration-overlay',
  imports: [ConfettiComponent, PlayerAvatarComponent],
  templateUrl: './celebration-overlay.component.html',
  styleUrl: './celebration-overlay.component.less',
  host: {
    '(document:pointerdown)': 'onPointerDown()',
    '(document:keydown.escape)': 'dismiss()',
  },
})
export class CelebrationOverlayComponent {
  private readonly celebrations = inject(CelebrationService);
  private readonly closeButton = viewChild<ElementRef<HTMLButtonElement>>('closeButton');

  protected readonly revealSeconds = CHAMPION_REVEAL_SECONDS;
  protected readonly nameOf = nameOf;
  protected readonly current = this.celebrations.current;

  protected readonly champion = computed(() => {
    const item = this.current();
    return item?.kind === 'champion' ? item : null;
  });
  protected readonly banner = computed(() => {
    const item = this.current();
    return item && item.kind !== 'champion' ? item : null;
  });
  protected readonly headline = computed(() => {
    const item = this.banner();
    if (!item) return '';
    return item.kind === 'victory' || item.kind === 'advance' ? nameOf(item.player) : item.title;
  });
  /** Long blader names shrink instead of running off a projector. */
  protected readonly nameScale = computed(() => {
    const champion = this.champion();
    const length = champion ? nameOf(champion.podium.champion).length : this.headline().length;
    return Math.min(1, 11 / Math.max(length, 1));
  });

  constructor() {
    let returnFocus: HTMLElement | null = null;
    effect(() => {
      if (this.champion()) {
        returnFocus ??= document.activeElement instanceof HTMLElement ? document.activeElement : null;
        this.closeButton()?.nativeElement.focus();
      } else {
        if (returnFocus?.isConnected) returnFocus.focus();
        returnFocus = null;
      }
    });
  }

  protected onPointerDown(): void {
    if (this.banner()) this.celebrations.dismiss();
  }

  protected dismiss(): void {
    if (this.current()) this.celebrations.dismiss();
  }

  /** The ceremony has a single control, so Tab stays on it. */
  protected trapTab(event: Event): void {
    event.preventDefault();
    this.closeButton()?.nativeElement.focus();
  }
}
