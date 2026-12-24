import { DOCUMENT } from '@angular/common';
import { Component, DestroyRef, effect, inject, OnInit, signal } from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { NgbDropdownModule } from '@ng-bootstrap/ng-bootstrap';
import { CelebrationOverlayComponent } from '../components/shared/celebration/celebration-overlay.component';
import { SocketMessageTypes } from '../generated/socket-message';
import { ConnectionStatus, WebSocketService } from '../services/web-socket.service';
import { RestTargetSettingsService } from '../services/rest-target-settings.service';
import { SoundService } from '../services/sound.service';

interface NavTab {
  id: string;
  label: string;
  path: string;
}

@Component({
  selector: 'app-root',
  imports: [RouterOutlet, RouterLink, RouterLinkActive, NgbDropdownModule, CelebrationOverlayComponent],
  templateUrl: './app.html',
  styleUrl: './app.less'
})
export class App implements OnInit {
  private readonly ws = inject(WebSocketService);
  private readonly document = inject(DOCUMENT);
  private readonly destroyRef = inject(DestroyRef);
  private readonly restTargetSettings = inject(RestTargetSettingsService);

  protected readonly sound = inject(SoundService);

  protected readonly title = 'Beyblade Tournament Manager';
  protected readonly serverVersion = signal('Connecting…');
  protected readonly settingsAnimation = signal<'open' | 'close' | ''>('');
  protected readonly theme = signal<'dark' | 'light'>('dark');
  protected readonly settingsModalOpen = signal(false);
  protected readonly restTargetIpDraft = signal('localhost');
  protected readonly restTargetPortDraft = signal('9001');
  protected readonly restTargetStatus = signal<'saved' | 'syncing' | 'synced'>('saved');
  protected readonly settingsError = signal('');

  protected readonly tabs: NavTab[] = [
    { id: 'bracket', label: 'Bracket', path: '/bracket' },
    { id: 'manage-tournament', label: 'Tournament', path: '/manage-tournament' },
    { id: 'manage-players', label: 'Bladers', path: '/manage-players' },
    { id: 'history', label: 'Hall of Champions', path: '/history' }
  ];

  protected readonly wsStatus = toSignal<ConnectionStatus, ConnectionStatus>(
    this.ws.status$,
    { initialValue: 'disconnected' }
  );
  /** Set after a short grace period, so a quick reconnect does not flash a warning. */
  protected readonly showOffline = signal(false);

  constructor() {
    effect((onCleanup) => {
      if (this.wsStatus() === 'connected') {
        this.showOffline.set(false);
        return;
      }
      const timer = setTimeout(() => this.showOffline.set(true), 1200);
      onCleanup(() => clearTimeout(timer));
    });
  }

  protected toggleSound(): void {
    this.sound.setEnabled(!this.sound.enabled());
    this.testSound();
  }

  protected testSound(): void {
    this.sound.play((board) => board.victory());
  }

  protected onVolumeInput(event: Event): void {
    this.sound.setVolume(Number((event.target as HTMLInputElement).value));
  }

  protected onSettingsOpenChange(isOpen: boolean): void {
    this.settingsAnimation.set(isOpen ? 'open' : 'close');
    setTimeout(() => this.settingsAnimation.set(''), 360);
  }

  protected openRestTargetSettings(): void {
    this.restTargetIpDraft.set(this.restTargetSettings.ip());
    this.restTargetPortDraft.set(String(this.restTargetSettings.port()));
    this.settingsError.set('');
    this.settingsModalOpen.set(true);
  }

  protected closeRestTargetSettings(): void {
    this.settingsModalOpen.set(false);
    this.settingsError.set('');
  }

  protected onRestTargetIpInput(event: Event): void {
    this.restTargetIpDraft.set((event.target as HTMLInputElement).value);
  }

  protected onRestTargetPortInput(event: Event): void {
    this.restTargetPortDraft.set((event.target as HTMLInputElement).value);
  }

  protected saveRestTargetSettings(): void {
    try {
      const settings = this.restTargetSettings.save(this.restTargetIpDraft(), this.restTargetPortDraft());
      this.settingsError.set('');
      this.settingsModalOpen.set(false);
      this.restTargetStatus.set(this.wsStatus() === 'connected' ? 'syncing' : 'saved');
      if (this.wsStatus() === 'connected') {
        this.sendRestTargetSettings(settings.ip, settings.port);
      }
    } catch (error) {
      this.settingsError.set(error instanceof Error ? error.message : 'Could not save REST target settings.');
    }
  }

  private sendRestTargetSettings(ip = this.restTargetSettings.ip(), port = this.restTargetSettings.port()): void {
    this.restTargetStatus.set('syncing');
    this.ws.sendJson({
      type: SocketMessageTypes.setRestTarget,
      requestId: null,
      payload: { ip, port }
    });
  }

  protected setTheme(theme: 'dark' | 'light'): void {
    this.theme.set(theme);
    this.applyTheme(theme);

    try {
      this.document.defaultView?.localStorage.setItem('beyblade-tournament-manager.theme', theme);
    } catch {
      // The theme still applies for this session if browser storage is unavailable.
    }
  }

  private restoreTheme(): void {
    try {
      const savedTheme = this.document.defaultView?.localStorage.getItem('beyblade-tournament-manager.theme');
      if (savedTheme === 'light' || savedTheme === 'dark') {
        this.theme.set(savedTheme);
      }
    } catch {
      // Use the default dark theme when browser storage is unavailable.
    }

    this.applyTheme(this.theme());
  }

  private applyTheme(theme: 'dark' | 'light'): void {
    this.document.documentElement.setAttribute('data-bs-theme', theme);
  }

  ngOnInit(): void {
    this.restoreTheme();

    this.ws.messages$
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((raw) => {
        try {
          const message = JSON.parse(raw) as {
            type?: string;
            payload?: { version?: string; ip?: string; port?: number };
          };
          if (message.type === SocketMessageTypes.serverVersion && message.payload?.version) {
            this.serverVersion.set(message.payload.version);
          } else if (message.type === SocketMessageTypes.restTargetUpdated &&
              message.payload &&
              typeof message.payload.ip === 'string' &&
              typeof message.payload.port === 'number' &&
              Number.isInteger(message.payload.port)) {
            this.restTargetSettings.applyServerSettings(message.payload.ip, message.payload.port);
            this.restTargetStatus.set('synced');
          }
        } catch {
          // Other socket consumers own their message parsing and validation.
        }
      });

    this.ws.status$
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((status) => {
        if (status === 'connected' && this.restTargetSettings.hasStoredOverride()) {
          this.sendRestTargetSettings();
        }
      });

    this.ws.connect();
  }
}