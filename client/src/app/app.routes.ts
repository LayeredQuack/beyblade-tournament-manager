import { Routes } from '@angular/router';

export const routes: Routes = [
  { path: '', redirectTo: 'bracket', pathMatch: 'full' },
  {
    path: 'bracket',
    loadComponent: () =>
      import('../components/pages/bracket/bracket.component').then((m) => m.BracketComponent)
  },
  {
    path: 'manage-tournament',
    loadComponent: () =>
      import('../components/pages/manage-tournament/manage-tournament.component').then((m) => m.ManageTournamentComponent)
  },
  // {
  //   path: 'manage-players',
  //   loadComponent: () =>
  //     import('./pages/manage-players-page.component').then((m) => m.ManagePlayersPageComponent)
  // },
  // {
  //   path: 'history',
  //   loadComponent: () =>
  //     import('./pages/tournament-history-page.component').then((m) => m.TournamentHistoryPageComponent)
  // },
  { path: '**', redirectTo: 'bracket' }
];