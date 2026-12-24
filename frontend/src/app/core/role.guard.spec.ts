import { TestBed } from '@angular/core/testing';
import { ActivatedRouteSnapshot, RouterStateSnapshot, UrlTree, provideRouter } from '@angular/router';
import { AuthService } from './auth.service';
import { Role } from './contracts';
import { homeFor } from './access';
import { roleGuard } from './role.guard';

describe('roleGuard', () => {
  let role: Role | undefined;
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [
      provideRouter([]), { provide: AuthService, useValue: { role: () => role, landing: () => homeFor(role) } },
    ] });
  });

  function check(roles: Role[]) {
    const route = { data: { roles } } as unknown as ActivatedRouteSnapshot;
    return TestBed.runInInjectionContext(() => roleGuard(route, {} as RouterStateSnapshot));
  }

  it('allows the assigned clinical role through the consultation route guard', () => {
    role = 'Doctor';
    expect(check(['Doctor'])).toBe(true);
  });

  it.each(['Receptionist', 'Admin'] as const)('denies consultation notes to %s', account => {
    role = account;
    const blocked = check(['Doctor']);
    expect(blocked).toBeInstanceOf(UrlTree);
    expect(blocked.toString()).toBe(homeFor(account));
  });

  it('sends patients and anonymous visitors to their own landing paths', () => {
    role = 'Patient';
    expect(check(['Admin']).toString()).toBe('/portal');
    role = undefined;
    expect(check(['Admin']).toString()).toBe('/login');
  });
});
