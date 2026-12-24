import { HttpBackend, HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { Observable, catchError, defer, finalize, map, of, shareReplay, tap, throwError } from 'rxjs';
import { homeFor } from './access';
import { LoginRequest, RefreshRequest, TokenResponse } from './contracts';

const sessionKey = 'citamed.session';

@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly http = new HttpClient(inject(HttpBackend));
  private readonly router = inject(Router);
  private readonly tokens = signal<TokenResponse | null>(restore());
  private generation = 0;
  private flight?: Observable<TokenResponse>;
  readonly session = this.tokens.asReadonly();
  readonly role = computed(() => this.session()?.role);
  readonly landing = computed(() => homeFor(this.role()));
  get sessionGeneration() { return this.generation; }

  login(credentials: LoginRequest) {
    return this.http.post<TokenResponse>('/api/auth/login', credentials).pipe(tap(tokens => {
      this.generation++;
      this.flight = undefined;
      this.store(tokens);
    }));
  }

  refresh(rejectedToken?: string): Observable<TokenResponse> {
    const current = this.session();
    if (!current || Date.parse(current.refreshTokenExpiresAt) <= Date.now()) {
      if (current) this.expire();
      return throwError(() => new HttpErrorResponse({ status: 401 }));
    }
    if (this.flight) return this.flight;
    if (rejectedToken && rejectedToken !== current.accessToken) return of(current);

    const generation = this.generation;
    const refresh = defer(() => this.http.post<TokenResponse>('/api/auth/refresh', this.refreshBody(current))).pipe(
      tap(tokens => {
        if (generation !== this.generation) throw new HttpErrorResponse({ status: 401 });
        this.store(tokens);
      }),
      catchError(error => {
        if (generation === this.generation) this.expire();
        return throwError(() => error);
      }),
      finalize(() => {
        if (this.flight === refresh) this.flight = undefined;
      }),
      shareReplay({ bufferSize: 1, refCount: false }),
    );
    this.flight = refresh;
    return refresh;
  }

  tokenForHub(): Observable<string> {
    const current = this.session();
    return current && Date.parse(current.accessTokenExpiresAt) > Date.now() + 30_000
      ? of(current.accessToken)
      : this.refresh().pipe(map(tokens => tokens.accessToken));
  }

  logout(): Observable<void> {
    const current = this.session();
    this.expire();
    return current ? this.http.post<void>('/api/auth/logout', this.refreshBody(current)) : of(undefined);
  }

  endSession() { this.expire(); }

  private refreshBody(tokens: TokenResponse): RefreshRequest {
    return { organizationId: tokens.organizationId, refreshToken: tokens.refreshToken };
  }

  private expire() {
    this.generation++;
    this.flight = undefined;
    this.store(null);
    void this.router.navigateByUrl('/login', { replaceUrl: true });
  }

  private store(tokens: TokenResponse | null) {
    this.tokens.set(tokens);
    try {
      if (tokens) sessionStorage.setItem(sessionKey, JSON.stringify(tokens));
      else sessionStorage.removeItem(sessionKey);
    } catch { /* Continue with the in-memory session when storage is disabled. */ }
  }
}

function restore(): TokenResponse | null {
  try {
    const raw = sessionStorage.getItem(sessionKey);
    if (!raw) return null;
    const saved: TokenResponse = JSON.parse(raw);
    if (typeof saved?.accessToken === 'string' && typeof saved.refreshToken === 'string' &&
        typeof saved.userId === 'string' && typeof saved.organizationId === 'string' &&
        ['Admin', 'Doctor', 'Receptionist', 'Patient'].includes(saved.role) &&
        Number.isFinite(Date.parse(saved.accessTokenExpiresAt)) && Date.parse(saved.refreshTokenExpiresAt) > Date.now()) {
      return saved;
    }
    sessionStorage.removeItem(sessionKey);
  } catch { /* Unavailable or invalid storage is an anonymous session. */ }
  return null;
}
