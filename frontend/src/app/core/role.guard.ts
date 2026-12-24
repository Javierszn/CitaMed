import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { AuthService } from './auth.service';
import { Role } from './contracts';

export const roleGuard: CanActivateFn = route => {
  const auth = inject(AuthService);
  const role = auth.role();
  const allowed: readonly Role[] = route.data['roles'] ?? [];
  return (role !== undefined && allowed.includes(role)) || inject(Router).parseUrl(auth.landing());
};
