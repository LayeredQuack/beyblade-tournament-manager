import { DOCUMENT } from '@angular/common';
import { Component, inject, OnInit, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { NgbDropdownModule, NgbNavModule } from '@ng-bootstrap/ng-bootstrap';
import { SocketMessageTypes } from '../generated/socket-message';
import { ConnectionStatus, WebSocketService } from '../services/web-socket.service';

interface NavTab {
  id: string;
  label: string;
  path: string;
}

@Component({
  selector: 'app-root',
  standalone: true,
  imports: [RouterOutlet, RouterLink, RouterLinkActive, NgbNavModule, NgbDropdownModule],
  templateUrl: './app.html',
  styleUrl: './app.less'
})
export class App implements OnInit {
  private readonly ws = inject(WebSocketService);
  private readonly document = inject(DOCUMENT);

  private readonly availableSilhouettes = [
    'assets/beyblade-silhouettes/draciel-g.png',
    'assets/beyblade-silhouettes/dragoon-gt.png',
    'assets/beyblade-silhouettes/dranzer-gt.png'
  ];

  protected readonly title = 'Beyblade Tournament Manager';
  protected readonly subtitle = 'Match Organizer';
  protected readonly serverVersion = signal('Connecting…');
  protected readonly settingsAnimation = signal<'open' | 'close' | ''>('');
  protected readonly theme = signal<'dark' | 'light'>('dark');
  protected readonly backgroundSilhouette = signal('assets/beyblade-silhouettes/draciel-g.png');

  protected readonly tabs: NavTab[] = [
    { id: 'bracket', label: 'Bracket Page', path: '/bracket' },
    { id: 'manage-tournament', label: 'Manage Tournament', path: '/manage-tournament' },
    { id: 'manage-players', label: 'Manage Bladers', path: '/manage-players' },
    { id: 'history', label: 'Tournament History', path: '/history' }
  ];

  protected readonly wsStatus = toSignal<ConnectionStatus, ConnectionStatus>(
    this.ws.status$,
    { initialValue: 'disconnected' }
  );

  protected onSettingsOpenChange(isOpen: boolean): void {
    this.settingsAnimation.set(isOpen ? 'open' : 'close');
    setTimeout(() => this.settingsAnimation.set(''), 360);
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

  private selectBackgroundSilhouette(): void {
    const index = Math.floor(Math.random() * this.availableSilhouettes.length);
    this.backgroundSilhouette.set(this.availableSilhouettes[index] ?? 'assets/beyblade-silhouettes/draciel-g.png');
  }

  ngOnInit(): void {
    this.restoreTheme();
    this.selectBackgroundSilhouette();

    this.ws.messages$
      .subscribe((raw) => {
        try {
          const message = JSON.parse(raw) as {
            type?: string;
            payload?: { version?: string };
          };
          if (message.type === SocketMessageTypes.serverVersion && message.payload?.version) {
            this.serverVersion.set(message.payload.version);
          }
        } catch {
          // Other socket consumers own their message parsing and validation.
        }
      });

    this.ws.connect();
  }
}