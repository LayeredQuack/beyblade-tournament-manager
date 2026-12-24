import { HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { AccessService } from './access.service';

/** Uploads and downloads go over HTTP, where the server cannot see the socket's login. */
export const operatorTokenInterceptor: HttpInterceptorFn = (request, next) => {
  const token = inject(AccessService).token();
  return next(token && request.url.startsWith('/api/')
    ? request.clone({ setHeaders: { 'X-Operator-Token': token } })
    : request);
};
