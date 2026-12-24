import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { provideIcons } from '@ng-icons/core';
import { lucideArrowLeft, lucideHeartPulse } from '@ng-icons/lucide';
import { routes } from './app.routes';
import { homeFor } from './core/access';
import { AuthService } from './core/auth.service';
import { Role } from './core/contracts';

describe('404 route', () => {
  it.each([undefined, 'Admin', 'Doctor', 'Patient'] as const)('routes unknown URLs to 404 with the correct home for %s', async (role: Role | undefined) => {
    TestBed.configureTestingModule({ providers: [
      provideRouter(routes), ...provideIcons({ lucideArrowLeft, lucideHeartPulse }),
      { provide: AuthService, useValue: { landing: () => homeFor(role) } },
    ] });

    const harness = await RouterTestingHarness.create('/una/ruta/inexistente');
    expect(TestBed.inject(Router).url).toBe('/not-found');
    expect(harness.routeNativeElement?.querySelector('h1')?.textContent).toBe('Página no encontrada');
    expect(harness.routeNativeElement?.querySelector('a')?.getAttribute('href')).toBe(homeFor(role));
  });
});
