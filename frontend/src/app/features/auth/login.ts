import { Component, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router } from '@angular/router';
import { NgIcon } from '@ng-icons/core';
import { AuthService } from '../../core/auth.service';
import { problemMessage } from '../../core/error.interceptor';
import { ToastService } from '../../shared/toast.service';
import { value } from '../../shared/state';
import { ActionButton, Brand } from '../../shared/ui';

const demoOrganization = 'be338755-d220-4ab4-a05f-315b95d14901';
const demoPassword = 'CitaMedDemo2026!';
const demos = [
  { label: 'Administración', email: 'admin@citamed.test', icon: 'lucideShieldCheck' },
  { label: 'Medicina general', email: 'elena@citamed.test', icon: 'lucideStethoscope' },
  { label: 'Recepción', email: 'recepcion@citamed.test', icon: 'lucideClipboardList' },
  { label: 'Paciente', email: 'mateo@citamed.test', icon: 'lucideUsers' },
];

@Component({
  imports: [ReactiveFormsModule, NgIcon, Brand, ActionButton],
  template: `
    <main class="login-layout">
      <aside class="login-aside">
        <cm-brand />
        <div class="login-editorial">
          <p class="login-location">San Luis Potosí, México</p>
          <h2>Clínica Médica<br>Lomas SLP</h2>
          <p>Una vista de los turnos de la clínica de demostración.</p>
          <section class="login-preview" aria-label="Agenda de demostración">
            <header><div><strong>Agenda de la clínica</strong><span>Consulta general y odontología</span></div><ng-icon name="lucideCalendarDays" /></header>
            <div class="preview-line"><time>08:00</time><strong>Medicina general</strong><span class="preview-state done">Completada</span></div>
            <div class="preview-line"><time>09:00</time><strong>Odontología</strong><span class="preview-state waiting">En espera</span></div>
            <div class="preview-line"><time>11:00</time><strong>Medicina general</strong><span class="preview-state confirmed">Confirmada</span></div>
          </section>
        </div>
        <div class="login-aside-footer"><ng-icon name="lucideShieldCheck" /> Acceso al expediente según el rol de cada cuenta</div>
      </aside>
      <section class="login-main">
        <div class="login-content">
          <div class="mobile-brand"><cm-brand /></div>
          <h1>Iniciar sesión</h1>
          <p class="intro">Accede al espacio de tu clínica o a tu portal.</p>
          <form [formGroup]="form" (ngSubmit)="submit()" class="form-stack">
            <label>Correo electrónico <input formControlName="email" type="email" autocomplete="username" placeholder="tu@clinica.mx" required></label>
            @if (form.controls.email.touched && form.controls.email.invalid) { <span class="field-error">Ingresa un correo válido.</span> }
            <label>Contraseña <input formControlName="password" type="password" autocomplete="current-password" placeholder="Tu contraseña" required></label>
            <details class="clinic-switch">
              <summary>Usar otra clínica</summary>
              <label>Identificador de la clínica <input formControlName="organizationId" autocomplete="off" placeholder="UUID de la clínica" required></label>
              @if (form.controls.organizationId.touched && form.controls.organizationId.invalid) { <span class="field-error">Ingresa un identificador válido.</span> }
            </details>
            @if (error()) { <p class="notice error" role="alert">{{ error() }}</p> }
            <div class="login-submit"><cm-action type="submit" variant="primary" icon="lucideArrowRight" [busy]="busy()">Entrar</cm-action></div>
          </form>
          <section class="demo-panel">
            <h2>Accesos rápidos de demo</h2>
            <div>
              @for (demo of demos; track demo.email) {
                <button type="button" class="btn secondary" [disabled]="busy()" (click)="fill(demo.email)"><ng-icon [name]="demo.icon" /> {{ demo.label }}</button>
              }
            </div>
          </section>
        </div>
      </section>
    </main>
  `,
})
export class LoginPage {
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  private readonly toasts = inject(ToastService);
  protected readonly demos = demos;
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly form = inject(FormBuilder).nonNullable.group({
    organizationId: [demoOrganization, [Validators.required, Validators.pattern(/^[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i)]],
    email: ['', [Validators.required, Validators.email, Validators.maxLength(254)]],
    password: ['', Validators.required],
  });

  fill(email: string) {
    this.form.setValue({ organizationId: demoOrganization, email, password: demoPassword });
    this.error.set('');
  }

  async submit() {
    if (this.busy()) return;
    this.form.markAllAsTouched();
    if (this.form.invalid) return;
    this.busy.set(true);
    this.error.set('');
    try {
      await value(this.auth.login(this.form.getRawValue()));
      await this.router.navigateByUrl(this.auth.landing(), { replaceUrl: true });
    } catch (error) {
      const message = await problemMessage(error);
      this.error.set(message);
      this.toasts.error(message);
    } finally { this.busy.set(false); }
  }
}
