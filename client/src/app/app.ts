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

  protected readonly title = 'Beyblade Tournament Manager';
  protected readonly subtitle = 'Match Organizer';
  protected readonly serverVersion = signal('Connecting…');
  protected readonly settingsAnimation = signal<'open' | 'close' | ''>('');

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

  ngOnInit(): void {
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