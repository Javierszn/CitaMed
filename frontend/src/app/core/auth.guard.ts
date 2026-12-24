import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { AuthService } from './auth.service';

export const authGuard: CanActivateFn = () =>
  inject(AuthService).session() !== null || inject(Router).parseUrl('/login');

export const guestGuard: CanActivateFn = () => {
  const auth = inject(AuthService);
  return auth.session() === null || inject(Router).parseUrl(auth.landing());
};
