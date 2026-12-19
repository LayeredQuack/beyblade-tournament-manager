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
  {
    path: 'manage-players',
    loadComponent: () =>
      import('../components/pages/manage-players/manage-players.component').then((m) => m.ManagePlayersComponent)
  },
  {
    path: 'history',
    loadComponent: () =>
      import('../components/pages/tournament-history/tournament-history-page.component').then(
        (m) => m.TournamentHistoryPageComponent
      )
  },
  { path: '**', redirectTo: 'bracket' }
];
