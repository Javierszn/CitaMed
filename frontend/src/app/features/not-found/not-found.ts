import { Component, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { NgIcon } from '@ng-icons/core';
import { AuthService } from '../../core/auth.service';
import { Brand } from '../../shared/ui';

@Component({
  imports: [Brand, RouterLink, NgIcon],
  template: `<main class="not-found"><cm-brand /><div class="not-found-card">
    <span class="not-found-code">404</span><h1>Página no encontrada</h1>
    <p>Verifica la dirección o vuelve a tu pantalla de inicio.</p>
    <a class="btn primary" [routerLink]="auth.landing()"><ng-icon name="lucideArrowLeft" /> Volver al inicio</a>
  </div></main>`,
})
export class NotFoundPage { protected readonly auth = inject(AuthService); }
