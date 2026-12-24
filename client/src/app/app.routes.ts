import { inject } from '@angular/core';
import { Routes } from '@angular/router';
import { AccessService } from '../services/access.service';
import { operatorGuard } from './operator.guard';

export const routes: Routes = [
  {
    path: '',
    pathMatch: 'full',
    redirectTo: () => (inject(AccessService).isOperator() ? '/bracket' : '/play'),
  },

  // Everyone
  {
    path: 'play',
    title: 'My matches',
    loadComponent: () => import('../components/pages/my-matches/my-matches.component').then((m) => m.MyMatchesComponent),
  },
  {
    path: 'bracket',
    title: 'Live',
    loadComponent: () => import('../components/pages/bracket/bracket.component').then((m) => m.BracketComponent),
  },
  {
    path: 'bladers',
    title: 'Bladers',
    loadComponent: () => import('../components/pages/bladers/bladers.component').then((m) => m.BladersComponent),
  },
  {
    path: 'bladers/:id',
    title: 'Blader profile',
    loadComponent: () =>
      import('../components/pages/bladers/blader-profile.component').then((m) => m.BladerProfileComponent),
  },
  {
    path: 'history',
    title: 'Hall of Champions',
    loadComponent: () =>
      import('../components/pages/tournament-history/tournament-history-page.component').then(
        (m) => m.TournamentHistoryPageComponent,
      ),
  },

  // The operator
  {
    path: 'manage-tournament',
    title: 'Tournament',
    canActivate: [operatorGuard],
    loadComponent: () =>
      import('../components/pages/manage-tournament/manage-tournament.component').then((m) => m.ManageTournamentComponent),
  },
  {
    path: 'manage-players',
    title: 'Manage bladers',
    canActivate: [operatorGuard],
    loadComponent: () =>
      import('../components/pages/manage-players/manage-players.component').then((m) => m.ManagePlayersComponent),
  },
  {
    path: 'changes',
    title: 'Change log',
    canActivate: [operatorGuard],
    loadComponent: () => import('../components/pages/change-log/change-log.component').then((m) => m.ChangeLogComponent),
  },
  {
    path: 'backups',
    title: 'Backups',
    canActivate: [operatorGuard],
    loadComponent: () => import('../components/pages/backups/backups.component').then((m) => m.BackupsComponent),
  },

  { path: '**', redirectTo: '' },
];
