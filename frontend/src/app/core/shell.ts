import { Component, computed, inject, signal } from '@angular/core';
import { ActivatedRoute, NavigationEnd, Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { NgIcon } from '@ng-icons/core';
import { filter } from 'rxjs';
import { AuthService } from './auth.service';
import { MemberState } from './member-state';
import { roleLabel, staff } from './access';
import { Role } from './contracts';
import { clinicDate, ClinicDatePipe } from '../shared/dates';
import { initials } from '../shared/presentation';
import { Actions, value } from '../shared/state';
import { ToastService } from '../shared/toast.service';
import { ActionButton, Brand } from '../shared/ui';
import { AssistantDrawer } from '../features/assistant/assistant';

interface NavLink { route: string; label: string; icon: string; roles: readonly Role[]; }
const navigation: readonly { label: string; links: readonly NavLink[] }[] = [
  { label: 'Consulta y recepción', links: [
    { route: '/dashboard', label: 'Resumen', icon: 'lucideLayoutDashboard', roles: staff },
    { route: '/waiting-room', label: 'Sala de espera', icon: 'lucideActivity', roles: staff },
    { route: '/appointments', label: 'Agenda', icon: 'lucideCalendarDays', roles: staff },
    { route: '/patients', label: 'Pacientes', icon: 'lucideUsers', roles: staff },
  ] },
  { label: 'Operación de la clínica', links: [
    { route: '/cash-register', label: 'Caja', icon: 'lucideWallet', roles: staff },
    { route: '/admin', label: 'Administración', icon: 'lucideSettings', roles: ['Admin'] },
    { route: '/audit', label: 'Auditoría', icon: 'lucideClipboardList', roles: ['Admin'] },
  ] },
  { label: '', links: [{ route: '/portal', label: 'Mi portal', icon: 'lucideCalendarDays', roles: ['Patient'] }] },
];

@Component({
  imports: [RouterOutlet, RouterLink, RouterLinkActive, NgIcon, Brand, ActionButton, ClinicDatePipe, AssistantDrawer],
  providers: [Actions],
  template: `
    <a class="skip" href="#main">Ir al contenido</a>
    <div class="shell" (keydown.escape)="menu.set(false)">
      @if (menu()) {
        <button type="button" class="sidebar-overlay" aria-label="Cerrar menú" (click)="menu.set(false)"></button>
      }
      <aside class="sidebar" [class.open]="menu()" id="site-menu">
        <a class="sidebar-brand" [routerLink]="auth.landing()" aria-label="CitaMed, inicio"><cm-brand /></a>
        <nav aria-label="Menú principal">
          @for (group of groups(); track group.label) {
            <div class="nav-group">
              @if (group.label) { <p>{{ group.label }}</p> }
              @for (link of group.links; track link.route) {
                <a [routerLink]="link.route" routerLinkActive="active" ariaCurrentWhenActive="page" (click)="menu.set(false)">
                  <ng-icon [name]="link.icon" /><span>{{ link.label }}</span>
                </a>
              }
            </div>
          }
        </nav>
        <div class="sidebar-account">
          <cm-action variant="quiet" icon="lucideLogOut" [busy]="actions.busy('logout')" (pressed)="logout()">Cerrar sesión</cm-action>
        </div>
      </aside>
      <div class="shell-body">
        <header class="topbar">
          <button type="button" class="icon-button menu-toggle" aria-label="Abrir menú" [attr.aria-expanded]="menu()" aria-controls="site-menu" (click)="menu.update(open => !open)"><ng-icon name="lucideMenu" /></button>
          <div class="topbar-location"><span><strong>{{ member.session()?.organizationName || 'CitaMed' }}</strong><small>{{ location() }}</small></span></div>
          <span class="topbar-date"><ng-icon name="lucideCalendarDays" /> {{ today() | clinicDate:'long' }}</span>
          <a class="topbar-profile" routerLink="/profile" routerLinkActive="active" ariaCurrentWhenActive="page"
            [attr.aria-label]="'Mi perfil · ' + name()" [title]="name() + ' · ' + label()">
            <span class="topbar-avatar">
              @if (member.avatar(); as photo) { <img [src]="photo" alt=""> }
              @else { {{ initials(name()) }} }
            </span>
            <span class="topbar-account"><strong>{{ name() }}</strong><small>{{ label() }}</small></span>
          </a>
        </header>
        <main class="workspace" id="main" tabindex="-1"><router-outlet /></main>
      </div>
    </div>
    @if (auth.role() && auth.role() !== 'Patient') { <cm-assistant /> }
  `,
})
export class Shell {
  protected readonly auth = inject(AuthService);
  protected readonly member = inject(MemberState);
  protected readonly initials = initials;
  protected readonly actions = inject(Actions);
  private readonly toasts = inject(ToastService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  protected readonly menu = signal(false);
  protected readonly location = signal('CitaMed');
  protected readonly today = signal(clinicDate());
  protected readonly label = computed(() => {
    const role = this.auth.role();
    return role ? roleLabel[role] : '';
  });
  protected readonly name = computed(() => this.member.session()?.fullName || this.label());
  protected readonly groups = computed(() => {
    const role = this.auth.role();
    if (!role) return [];
    return navigation.map(group => ({ ...group, links: group.links.filter(link => link.roles.includes(role)) }))
      .filter(group => group.links.length > 0);
  });

  constructor() {
    this.router.events.pipe(filter(event => event instanceof NavigationEnd), takeUntilDestroyed()).subscribe(() => {
      this.location.set(this.route.firstChild?.snapshot.data['label'] ?? 'CitaMed');
      this.today.set(clinicDate());
      this.menu.set(false);
    });
  }

  logout() {
    void this.actions.run('logout', async () => {
      try { await value(this.auth.logout()); }
      catch { this.toasts.error('Se cerró la sesión en este navegador. No se pudo confirmar la revocación en el servidor.'); }
    });
  }
}
