import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { catchError, switchMap, throwError } from 'rxjs';
import { AuthService } from './auth.service';

const anonymousPaths = new Set(['/api/auth/login', '/api/auth/refresh', '/api/auth/logout']);

export const authInterceptor: HttpInterceptorFn = (request, next) => {
  if (!request.url.startsWith('/api/') || anonymousPaths.has(request.url)) return next(request);
  const auth = inject(AuthService);
  const session = auth.session();
  if (!session) return next(request);
  const generation = auth.sessionGeneration;

  const bearer = (accessToken: string) => request.clone({ setHeaders: { Authorization: `Bearer ${accessToken}` } });
  return next(bearer(session.accessToken)).pipe(catchError(error => {
    if (!(error instanceof HttpErrorResponse) || error.status !== 401 ||
        auth.sessionGeneration !== generation) {
      return throwError(() => error);
    }
    // Calling the next handler directly allows exactly one retry through this interceptor.
    return auth.refresh(session.accessToken).pipe(switchMap(tokens => next(bearer(tokens.accessToken))));
  }));
};
