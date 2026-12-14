import { Routes } from '@angular/router';

export const routes: Routes = [
  { path: '', redirectTo: 'bracket', pathMatch: 'full' },
  // {
  //   path: 'bracket',
  //   loadComponent: () =>
  //     import('./pages/bracket-page.component').then((m) => m.BracketPageComponent)
  // },
  // {
  //   path: 'manage-tournament',
  //   loadComponent: () =>
  //     import('./pages/manage-tournament-page.component').then((m) => m.ManageTournamentPageComponent)
  // },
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