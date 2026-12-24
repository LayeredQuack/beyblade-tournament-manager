import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { AccessService } from '../services/access.service';

/** Pages only the operator sees, in menu order. */
export const operatorPages = [
  { label: 'Tournament', path: '/manage-tournament' },
  { label: 'Manage bladers', path: '/manage-players' },
  { label: 'Change log', path: '/changes' },
  { label: 'Backups', path: '/backups' },
];

export const isOperatorPage = (url: string) => operatorPages.some((page) => url.startsWith(page.path));

export const operatorGuard: CanActivateFn = () =>
  inject(AccessService).isOperator() || inject(Router).createUrlTree(['/']);
