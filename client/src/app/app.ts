import { DOCUMENT } from '@angular/common';
import { Component, computed, effect, inject, OnInit, signal, untracked } from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { NgbDropdownModule } from '@ng-bootstrap/ng-bootstrap';
import { CelebrationOverlayComponent } from '../components/shared/celebration/celebration-overlay.component';
import { JoinDialogComponent } from '../components/shared/dialogs/join-dialog.component';
import { OperatorDialogComponent } from '../components/shared/dialogs/operator-dialog.component';
import { RestTargetDialogComponent } from '../components/shared/dialogs/rest-target-dialog.component';
import { SocketMessageTypes } from '../generated/socket-message';
import { AccessService } from '../services/access.service';
import { PageReloadService } from '../services/page-reload.service';
import { RestTargetSettingsService } from '../services/rest-target-settings.service';
import { ServerInfoService } from '../services/server-info.service';
import { SoundService } from '../services/sound.service';
import { TournamentService } from '../services/tournament-service';
import { ConnectionStatus, WebSocketService } from '../services/web-socket.service';
import { isOperatorPage, operatorPages } from './operator.guard';

type OpenDialog = 'login' | 'set-pin' | 'join' | 'rest-target';

@Component({
  selector: 'app-root',
  imports: [
    RouterOutlet, RouterLink, RouterLinkActive, NgbDropdownModule, CelebrationOverlayComponent,
    JoinDialogComponent, OperatorDialogComponent, RestTargetDialogComponent,
  ],
  templateUrl: './app.html',
  styleUrl: './app.less',
})
export class App implements OnInit {
  // Created first, so that an operator is logged back in before anything else is requested.
  protected readonly access = inject(AccessService);
  private readonly ws = inject(WebSocketService);
  private readonly document = inject(DOCUMENT);
  private readonly router = inject(Router);
  private readonly tournaments = inject(TournamentService);
  private readonly restTargetSettings = inject(RestTargetSettingsService);

  protected readonly server = inject(ServerInfoService);
  protected readonly sound = inject(SoundService);

  protected readonly title = 'Beyblade Tournament Manager';
  protected readonly settingsAnimation = signal<'open' | 'close' | ''>('');
  protected readonly theme = signal<'dark' | 'light'>('dark');
  protected readonly dialog = signal<OpenDialog | null>(null);

  protected readonly tabs = [
    { label: 'My matches', path: '/play' },
    { label: 'Live', path: '/bracket' },
    { label: 'Bladers', path: '/bladers' },
    { label: 'Hall of Champions', path: '/history' },
  ];
  protected readonly operatorTabs = computed(() => (this.access.isOperator() ? operatorPages : []));

  protected readonly wsStatus = toSignal<ConnectionStatus, ConnectionStatus>(
    this.ws.status$,
    { initialValue: 'disconnected' }
  );
  /** Set after a short grace period, so a quick reconnect does not flash a warning. */
  protected readonly showOffline = signal(false);

  constructor() {
    inject(PageReloadService);

    effect((onCleanup) => {
      if (this.wsStatus() === 'connected') {
        this.showOffline.set(false);
        return;
      }
      const timer = setTimeout(() => this.showOffline.set(true), 1200);
      onCleanup(() => clearTimeout(timer));
    });

    effect(() => {
      if (!this.access.isOperator() && untracked(() => isOperatorPage(this.router.url))) {
        void this.router.navigateByUrl('/');
      }
    });

    effect(() => {
      if (this.wsStatus() === 'connected' && this.access.isOperator() && this.restTargetSettings.hasStoredOverride()) {
        untracked(() => this.sendRestTarget());
      }
    });

    this.ws.messages$.pipe(takeUntilDestroyed()).subscribe((raw) => this.onMessage(raw));
  }

  ngOnInit(): void {
    this.restoreTheme();
    this.ws.connect();
  }

  /** Players start on their own page; the operator is there to run the event. */
  protected onLoggedIn(): void {
    if (this.router.url !== '/' && !this.router.url.startsWith('/play')) return;
    void this.router.navigateByUrl(this.tournaments.currentTournament() ? '/bracket' : '/manage-tournament');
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

  protected sendRestTarget(): void {
    this.ws.sendJson({
      type: SocketMessageTypes.setRestTarget,
      requestId: null,
      payload: { ip: this.restTargetSettings.ip(), port: this.restTargetSettings.port() },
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

  private onMessage(raw: string): void {
    try {
      const message = JSON.parse(raw) as { type?: string; payload?: { ip?: unknown; port?: unknown } };
      const { ip, port } = message.payload ?? {};
      if (message.type === SocketMessageTypes.restTargetUpdated && typeof ip === 'string' && typeof port === 'number') {
        this.restTargetSettings.applyServerSettings(ip, port);
      }
    } catch {
      // Other socket consumers own their message parsing and validation.
    }
  }
}
