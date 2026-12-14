import { Component } from '@angular/core';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { NgbNavModule } from '@ng-bootstrap/ng-bootstrap';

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
export class App {
  protected readonly title = 'Beyblade Tournament Manager';
  protected readonly subtitle = 'Match Organizer';

  protected readonly tabs: NavTab[] = [
    { id: 'bracket', label: 'Bracket Page', path: '/bracket' },
    { id: 'manage-tournament', label: 'Manage Tournament', path: '/manage-tournament' },
    { id: 'manage-players', label: 'Manage Players', path: '/manage-players' },
    { id: 'history', label: 'Tournament History', path: '/history' }
  ];
}