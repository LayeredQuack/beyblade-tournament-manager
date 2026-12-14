import { Component, inject, OnInit } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { NgbNavModule } from '@ng-bootstrap/ng-bootstrap';
import { ConnectionStatus, WebSocketService } from '../services/web-socket.service';

interface NavTab {
  id: string;
  label: string;
  path: string;
}

@Component({
  selector: 'app-root',
  standalone: true,
  imports: [RouterOutlet, RouterLink, RouterLinkActive, NgbNavModule],
  templateUrl: './app.html',
  styleUrl: './app.less'
})
export class App implements OnInit {
  private readonly ws = inject(WebSocketService);

  protected readonly title = 'Beyblade Tournament Manager';
  protected readonly subtitle = 'Match Organizer';

  protected readonly tabs: NavTab[] = [
    { id: 'bracket', label: 'Bracket Page', path: '/bracket' },
    { id: 'manage-tournament', label: 'Manage Tournament', path: '/manage-tournament' },
    { id: 'manage-players', label: 'Manage Players', path: '/manage-players' },
    { id: 'history', label: 'Tournament History', path: '/history' }
  ];

  protected readonly wsStatus = toSignal<ConnectionStatus, ConnectionStatus>(
    this.ws.status$,
    { initialValue: 'disconnected' }
  );

  ngOnInit(): void {
    this.ws.connect();
  }
}