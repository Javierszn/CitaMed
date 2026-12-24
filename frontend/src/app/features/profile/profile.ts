import { Component, OnInit, computed, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { AuthService } from '../../core/auth.service';
import { allPages, ClinicApi } from '../../core/clinic-api';
import { DoctorDto, OrganizationRequest, ProfileDto } from '../../core/contracts';
import { MemberState } from '../../core/member-state';
import { MxnPipe } from '../../shared/dates';
import { initials, nullable } from '../../shared/presentation';
import { Actions, ViewData, value } from '../../shared/state';
import { ToastService } from '../../shared/toast.service';
import { ActionButton, LoadState } from '../../shared/ui';

const avatarLimit = 2 * 1024 * 1024;

@Component({
  imports: [FormsModule, MxnPipe, ActionButton, LoadState],
  providers: [Actions],
  template: `
    <div class="page-heading">
      <div><h1>Mi perfil</h1><p>Actualiza tus datos personales y las preferencias de tu cuenta.</p></div>
    </div>
    <cm-load-state [loading]="profile.loading()" [failed]="profile.failed()">
      @if (profile.data(); as account) {
        <div class="profile-grid">
          <section class="panel section-pad">
            <h2>Datos personales y foto</h2>
            <div class="profile-photo-row">
              <span class="profile-avatar">
                @if (member.avatar(); as photo) { <img [src]="photo" alt=""> }
                @else { {{ initials(fullName || account.session.fullName) }} }
              </span>
              <div class="form-stack photo-actions">
                <span class="muted">JPG o PNG · hasta 2 MB</span>
                <input #picker class="sr-only" tabindex="-1" type="file" accept="image/jpeg,image/png,.jpg,.jpeg,.png"
                  aria-label="Seleccionar foto de perfil" (change)="upload(picker)">
                <div class="row-actions">
                  <cm-action icon="lucideUpload" [busy]="actions.busy('upload')" [disabled]="actions.busy('remove')"
                    (pressed)="picker.click()">Subir foto</cm-action>
                  @if (hasAvatar()) {
                    <cm-action variant="quiet" [busy]="actions.busy('remove')" [disabled]="actions.busy('upload')"
                      (pressed)="remove()">Quitar foto</cm-action>
                  }
                </div>
              </div>
            </div>
            <form class="form-stack" #nameForm="ngForm" (ngSubmit)="saveName()">
              <label>Nombre completo <input name="fullName" autocomplete="name" [(ngModel)]="fullName" maxlength="160" required></label>
              <label>Correo electrónico <input [value]="account.email.toLowerCase()" type="email" readonly></label>
              <div class="modal-actions"><cm-action type="submit" variant="primary" [disabled]="nameForm.invalid === true" [busy]="actions.busy('name')">Guardar datos</cm-action></div>
            </form>
          </section>
          <section class="panel section-pad">
            <h2>Cambiar contraseña</h2>
            <p class="muted">Al guardar, se cerrarán todas tus sesiones y volverás a iniciar sesión.</p>
            <form class="form-stack" #passwordForm="ngForm" (ngSubmit)="savePassword()">
              <label>Contraseña actual <input type="password" name="current" autocomplete="current-password" [(ngModel)]="currentPassword" required></label>
              <label>Contraseña nueva <input type="password" name="new" autocomplete="new-password" [(ngModel)]="newPassword" required></label>
              <label>Confirma la contraseña nueva <input type="password" name="confirm" autocomplete="new-password" [(ngModel)]="confirmPassword" required></label>
              <div class="modal-actions"><cm-action type="submit" variant="primary" [disabled]="passwordForm.invalid === true" [busy]="actions.busy('password')">Cambiar contraseña</cm-action></div>
            </form>
          </section>
          @if (auth.role() === 'Admin') {
            <section class="panel section-pad profile-wide">
              <h2>Clínica</h2>
              <cm-load-state [loading]="clinic.loading()" [failed]="clinic.failed()">
                @if (clinic.data(); as organization) {
                  <form class="form-stack" #clinicForm="ngForm" (ngSubmit)="saveClinic(organization)">
                    <div class="form-grid">
                      <label>Nombre de la clínica <input name="name" [(ngModel)]="organization.name" maxlength="160" required></label>
                      <label>Dirección <input name="address" [(ngModel)]="organization.clinicAddress" maxlength="300" required></label>
                      <label>Teléfono <input name="phone" type="tel" [(ngModel)]="organization.phone" maxlength="32" required></label>
                      <label>WhatsApp <input name="whatsApp" type="tel" [(ngModel)]="organization.whatsAppPhone" maxlength="32"></label>
                    </div>
                    <div class="modal-actions"><cm-action type="submit" variant="primary" [disabled]="clinicForm.invalid === true" [busy]="actions.busy('clinic')">Guardar clínica</cm-action></div>
                  </form>
                }
              </cm-load-state>
            </section>
          }
          @if (auth.role() === 'Doctor') {
            <section class="panel section-pad profile-wide">
              <h2>Consulta médica</h2>
              <cm-load-state [loading]="doctor.loading()" [failed]="doctor.failed()">
                @if (doctor.data(); as info) {
                  <dl class="profile-facts">
                    <div><dt>Especialidad</dt><dd>{{ info.specialty }}</dd></div>
                    <div><dt>Cédula profesional</dt><dd>{{ info.professionalLicense }}</dd></div>
                    <div><dt>Duración del turno</dt><dd>{{ info.defaultSlotMinutes }} min</dd></div>
                    <div><dt>Tarifa de consulta</dt><dd>{{ info.consultationFee | mxn }} MXN</dd></div>
                  </dl>
                } @else { <p class="muted">Tu clínica aún no ha habilitado un perfil de consulta.</p> }
              </cm-load-state>
            </section>
          }
        </div>
      }
    </cm-load-state>
  `,
})
export class ProfilePage implements OnInit {
  private readonly api = inject(ClinicApi);
  private readonly toast = inject(ToastService);
  protected readonly auth = inject(AuthService);
  protected readonly member = inject(MemberState);
  protected readonly actions = inject(Actions);
  protected readonly initials = initials;
  protected readonly profile = new ViewData<ProfileDto | null>(null);
  protected readonly clinic = new ViewData<OrganizationRequest | null>(null);
  protected readonly doctor = new ViewData<DoctorDto | null>(null);
  protected readonly hasAvatar = computed(() => this.member.session()?.hasAvatar ?? this.profile.data()?.session.hasAvatar ?? false);
  protected fullName = '';
  protected currentPassword = '';
  protected newPassword = '';
  protected confirmPassword = '';

  ngOnInit() {
    void this.profile.load(async () => {
      const profile = await value(this.api.profile());
      this.fullName = profile.session.fullName;
      this.member.update(profile.session);
      return profile;
    });
    if (this.auth.role() === 'Admin') void this.clinic.load(() => value(this.api.organization()));
    if (this.auth.role() === 'Doctor') void this.doctor.load(async () => {
      const doctors = await allPages(page => this.api.doctors(page));
      return doctors.find(doctor => doctor.userId === this.auth.session()?.userId) ?? null;
    });
  }

  saveName() {
    const fullName = this.fullName.trim();
    if (!fullName) return;
    void this.actions.run('name', async () => {
      const saved = await value(this.api.updateProfile(fullName));
      this.profile.data.set(saved);
      this.member.update(saved.session);
      this.fullName = saved.session.fullName;
      this.toast.success('Datos personales guardados.');
    });
  }

  upload(input: HTMLInputElement) {
    const file = input.files?.[0];
    input.value = '';
    if (!file) return;
    if (file.size < 1 || file.size > avatarLimit || !/\.(jpe?g|png)$/i.test(file.name)) {
      this.toast.error('Elige una foto JPG o PNG de hasta 2 MB.');
      return;
    }
    void this.actions.run('upload', async () => {
      await value(this.api.uploadAvatar(file));
      await this.member.refresh();
      this.toast.success('Foto de perfil actualizada.');
    });
  }

  remove() {
    void this.actions.run('remove', async () => {
      await value(this.api.removeAvatar());
      await this.member.refresh();
      this.toast.success('Foto de perfil eliminada.');
    });
  }

  savePassword() {
    if (!this.currentPassword || !this.newPassword) return;
    const length = new TextEncoder().encode(this.newPassword).length;
    if (length < 12 || length > 72) {
      this.toast.error('La contraseña nueva debe tener entre 12 y 72 bytes UTF-8.');
      return;
    }
    if (this.newPassword !== this.confirmPassword) {
      this.toast.error('Las contraseñas nuevas no coinciden.');
      return;
    }
    void this.actions.run('password', async () => {
      await value(this.api.changePassword(this.currentPassword, this.newPassword));
      this.toast.success('Contraseña cambiada. Inicia sesión con la nueva contraseña.');
      this.auth.endSession();
    });
  }

  saveClinic(organization: OrganizationRequest) {
    const { name, clinicAddress, phone, whatsAppPhone } = organization;
    void this.actions.run('clinic', async () => {
      const saved = await value(this.api.updateOrganization({ name, clinicAddress, phone, whatsAppPhone: nullable(whatsAppPhone) }));
      this.clinic.data.set(saved);
      await this.member.refresh();
      this.toast.success('Datos de la clínica guardados.');
    });
  }
}
