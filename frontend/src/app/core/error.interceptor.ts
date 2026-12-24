import { HttpContextToken, HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { catchError, from, mergeMap, throwError } from 'rxjs';
import { ToastService } from '../shared/toast.service';
import { ProblemDetails } from './contracts';

export const QUIET_STATUSES = new HttpContextToken<readonly number[]>(() => []);
export const MISSING_MESSAGE = new HttpContextToken<string>(() => '');

const messages: Record<number, string> = {
  0: 'El servidor no responde. Comprueba tu conexión e inténtalo de nuevo.',
  400: 'Revisa los datos del formulario.',
  401: 'Tu sesión no es válida o venció. Vuelve a iniciar sesión.',
  403: 'Tu cuenta no tiene permiso para realizar esta acción.',
  404: 'El recurso solicitado no está disponible.',
  409: 'Otra operación modificó el recurso. Actualiza y vuelve a intentar.',
  429: 'Hay demasiadas solicitudes. Espera un momento e inténtalo de nuevo.',
};

export const errorInterceptor: HttpInterceptorFn = (request, next) => {
  const toasts = inject(ToastService);
  return next(request).pipe(catchError(error => {
    if (!(error instanceof HttpErrorResponse) || request.context.get(QUIET_STATUSES).includes(error.status)) {
      return throwError(() => error);
    }
    return from(problemMessage(error, request.context.get(MISSING_MESSAGE))).pipe(mergeMap(message => {
      toasts.error(message);
      return throwError(() => error);
    }));
  }));
};

export async function problemMessage(error: unknown, missingMessage = ''): Promise<string> {
  if (!(error instanceof HttpErrorResponse)) return 'No se pudo completar la operación.';
  if (error.status === 404 && missingMessage) return missingMessage;
  let problem: ProblemDetails | undefined;
  try {
    const body: unknown = error.error instanceof Blob ? await error.error.text() : error.error;
    problem = typeof body === 'string' ? JSON.parse(body) : body && typeof body === 'object' ? (body as ProblemDetails) : undefined;
  } catch { /* A non-JSON error response is handled by its status code. */ }
  const validation = Object.values(problem?.errors ?? {}).filter(Array.isArray).flat().slice(0, 3);
  if (validation.length) return validation.join(' ');
  if (error.status > 0 && error.status < 500 && problem?.detail) return problem.detail;
  return messages[error.status] ?? 'Ocurrió un error en el servidor. Inténtalo de nuevo.';
}
