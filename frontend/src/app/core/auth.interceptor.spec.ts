import { HttpClient, HttpErrorResponse, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { authInterceptor } from './auth.interceptor';
import { AuthService } from './auth.service';
import { TokenResponse } from './contracts';

const input = { organizationId: 'test-org', email: 'test@citamed.test', password: 'cita-med-test' };
const base: TokenResponse = {
  organizationId: input.organizationId, userId: 'test-user', role: 'Receptionist',
  accessToken: 'first-access', refreshToken: 'first-refresh',
  accessTokenExpiresAt: '2099-01-01T00:00:00Z', refreshTokenExpiresAt: '2099-01-02T00:00:00Z',
};
const rotated = { ...base, accessToken: 'second-access', refreshToken: 'second-refresh' };
const unauthorized = { status: 401, statusText: 'Unauthorized' };

describe('authInterceptor', () => {
  let http: HttpClient;
  let backend: HttpTestingController;
  let auth: AuthService;

  beforeEach(() => {
    sessionStorage.clear();
    TestBed.configureTestingModule({ providers: [
      provideRouter([]), provideHttpClient(withInterceptors([authInterceptor])), provideHttpClientTesting(),
    ] });
    http = TestBed.inject(HttpClient);
    backend = TestBed.inject(HttpTestingController);
    auth = TestBed.inject(AuthService);
    auth.login(input).subscribe();
    const login = backend.expectOne('/api/auth/login');
    expect(login.request.headers.has('Authorization')).toBe(false);
    login.flush(base);
  });

  afterEach(() => { backend.verify(); sessionStorage.clear(); });

  it('shares one rotation between concurrent 401s and reuses the new token for late 401s', () => {
    const results: unknown[] = [];
    for (const endpoint of ['appointments', 'patients', 'charges']) {
      http.get(`/api/${endpoint}`).subscribe(result => results.push(result));
    }
    const appointment = backend.expectOne('/api/appointments');
    const patients = backend.expectOne('/api/patients');
    const late = backend.expectOne('/api/charges');
    expect(appointment.request.headers.get('Authorization')).toBe('Bearer first-access');

    appointment.flush(null, unauthorized);
    patients.flush(null, unauthorized);
    const rotation = backend.expectOne('/api/auth/refresh');
    expect(rotation.request.headers.has('Authorization')).toBe(false);
    expect(rotation.request.body).toEqual({ organizationId: input.organizationId, refreshToken: 'first-refresh' });
    rotation.flush(rotated);
    late.flush(null, unauthorized);
    backend.expectNone('/api/auth/refresh');

    for (const endpoint of ['appointments', 'patients', 'charges']) {
      const replay = backend.expectOne(`/api/${endpoint}`);
      expect(replay.request.headers.get('Authorization')).toBe('Bearer second-access');
      replay.flush([]);
    }
    expect(results).toHaveLength(3);
    expect(auth.session()?.refreshToken).toBe('second-refresh');
  });

  it('retries the original request at most once', () => {
    const errors: HttpErrorResponse[] = [];
    http.get('/api/appointments').subscribe({ error: error => errors.push(error) });
    backend.expectOne('/api/appointments').flush(null, unauthorized);
    backend.expectOne('/api/auth/refresh').flush(rotated);
    backend.expectOne('/api/appointments').flush(null, unauthorized);
    backend.expectNone('/api/auth/refresh');
    expect(errors[0]?.status).toBe(401);
  });

  it('clears the session if the family can no longer be refreshed', () => {
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigateByUrl').mockResolvedValue(true);
    const errors: unknown[] = [];
    http.get('/api/appointments').subscribe({ error: error => errors.push(error) });
    backend.expectOne('/api/appointments').flush(null, unauthorized);
    backend.expectOne('/api/auth/refresh').flush(null, unauthorized);
    backend.expectNone('/api/appointments');
    expect(errors).toHaveLength(1);
    expect(auth.session()).toBeNull();
    expect(navigate).toHaveBeenCalledWith('/login', { replaceUrl: true });
  });

  it('does not attach credentials to an external request', () => {
    http.get('https://example.test/api/appointments').subscribe();
    const request = backend.expectOne('https://example.test/api/appointments');
    expect(request.request.headers.has('Authorization')).toBe(false);
    request.flush([]);
  });

  it('authenticates the protected session endpoint', () => {
    http.get('/api/auth/session').subscribe();
    const request = backend.expectOne('/api/auth/session');
    expect(request.request.headers.get('Authorization')).toBe('Bearer first-access');
    request.flush({});
  });
});
