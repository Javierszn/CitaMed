import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { canCashier } from '../../core/access';
import { AuthService } from '../../core/auth.service';
import { allPages, ClinicApi } from '../../core/clinic-api';
import { AppointmentDto, Gender, PatientDetails, PatientDto, UserDto } from '../../core/contracts';
import { ClinicDatePipe, ClockTimePipe, addDays, clinicDate, dayCount } from '../../shared/dates';
import { genders, initials, nullable } from '../../shared/presentation';
import { Actions, ViewData, saveFile, value } from '../../shared/state';
import { ToastService } from '../../shared/toast.service';
import { ActionButton, EmptyState, LoadState, Modal, Paginator, StatusBadge } from '../../shared/ui';

const blank: PatientDetails = { fullName: '', birthDate: '', gender: 'Unspecified', phone: '',
  whatsAppPhone: '', email: '', allergies: '', emergencyContact: '' };

@Component({
  imports: [FormsModule, RouterLink, ClinicDatePipe, ClockTimePipe, ActionButton, EmptyState, LoadState, Modal, Paginator, StatusBadge],
  providers: [Actions],
  template: `
    <div class="page-heading"><div><h1>Pacientes</h1><p>Directorio de pacientes y datos de contacto.</p></div>
      @if (editable()) { <cm-action icon="lucidePlus" variant="primary" (pressed)="edit(null)">Nuevo paciente</cm-action> }
    </div>
    <section class="panel">
      <header class="panel-head"><div><h2>Directorio</h2></div>
        <form class="filters" (ngSubmit)="goTo(1)">
          <label class="sr-only" for="search-patient">Buscar por nombre o teléfono</label>
          <input id="search-patient" name="search" type="search" [(ngModel)]="search" maxlength="160" placeholder="Nombre o teléfono">
          <cm-action type="submit" icon="lucideSearch" [busy]="list.loading()">Buscar</cm-action>
        </form>
      </header>
      <cm-load-state [loading]="list.loading()" [failed]="list.failed()">
        @if (list.data().length) {
          <div class="table-wrap"><table class="data-table">
            <thead><tr><th scope="col">Paciente</th><th scope="col">Nacimiento</th><th scope="col">Teléfono</th><th scope="col">Correo</th><th scope="col">Acciones</th></tr></thead>
            <tbody>@for (patient of list.data(); track patient.id) {
              <tr>
                <td><span class="person"><span class="avatar">{{ initials(patient.fullName) }}</span><strong>{{ patient.fullName }}</strong></span></td>
                <td>{{ patient.birthDate | clinicDate }}</td><td>{{ patient.phone }}</td><td>{{ patient.email || '—' }}</td>
                <td><div class="row-actions">
                  @if (editable()) { <cm-action variant="quiet" (pressed)="edit(patient)">Editar</cm-action> }
                  @if (auth.role() === 'Doctor') { <cm-action icon="lucideFileText" (pressed)="openHistory(patient)">Historial</cm-action> }
                </div></td>
              </tr>
            }</tbody>
          </table></div>
        } @else { <cm-empty title="Sin pacientes para esta búsqueda" detail="Busca por nombre o teléfono." icon="lucideUsers" /> }
      </cm-load-state>
      <cm-pagination [page]="page()" [count]="list.data().length" [busy]="list.loading()" (change)="goTo($event)" />
    </section>
    @if (editing()) {
      <cm-modal [title]="editId ? 'Editar paciente' : 'Nuevo paciente'" [wide]="true" [locked]="actions.busy('patient')" (closed)="editing.set(false)">
        <form class="form-stack" #patientForm="ngForm" (ngSubmit)="save()">
          <div class="form-grid">
            <label class="full-width">Nombre completo <input name="fullName" [(ngModel)]="form.fullName" maxlength="160" required></label>
            <label>Fecha de nacimiento <input type="date" name="birthDate" [(ngModel)]="form.birthDate" min="1900-01-01" [max]="today" required></label>
            <label>Género <select name="gender" [(ngModel)]="form.gender">
              @for (gender of genderOptions; track gender) { <option [value]="gender">{{ genderNames[gender] }}</option> }
            </select></label>
            <label>Teléfono <input type="tel" name="phone" [(ngModel)]="form.phone" maxlength="32" required></label>
            <label>WhatsApp <input type="tel" name="whatsAppPhone" [(ngModel)]="form.whatsAppPhone" maxlength="32"></label>
            <label>Correo electrónico <input type="email" name="email" [(ngModel)]="form.email" maxlength="254" email></label>
            <label>Contacto de emergencia <input name="emergencyContact" [(ngModel)]="form.emergencyContact" maxlength="300"></label>
            @if (auth.role() === 'Admin') {
              <label class="full-width">Alergias <textarea name="allergies" [(ngModel)]="form.allergies" rows="2" maxlength="1000"></textarea></label>
              @if (!editId) {
                <label class="full-width">Cuenta de portal
                  <select name="portalUser" [(ngModel)]="userId"><option value="">Sin cuenta vinculada</option>
                    @for (user of users.data(); track user.id) { <option [value]="user.id">{{ user.fullName }} · {{ user.email }}</option> }
                  </select>
                </label>
              }
            }
          </div>
          <div class="modal-actions">
            <cm-action [disabled]="actions.busy('patient')" (pressed)="editing.set(false)">Volver</cm-action>
            <cm-action type="submit" variant="primary" [busy]="actions.busy('patient')" [disabled]="patientForm.invalid === true">Guardar paciente</cm-action>
          </div>
        </form>
      </cm-modal>
    }
    @if (historyPatient(); as patient) {
      <cm-modal title="Historial de consultas" [detail]="patient.fullName" [wide]="true" (closed)="closeHistory()">
        <div class="form-stack">
          <p class="notice">Alergias · {{ patient.allergies || 'Sin registro' }}</p>
          <form class="filters" (ngSubmit)="loadHistory()">
            <label>Desde <input type="date" name="from" [(ngModel)]="historyFrom" required></label>
            <label>Hasta <input type="date" name="to" [(ngModel)]="historyTo" required></label>
            <cm-action type="submit" icon="lucideSearch" [busy]="history.loading()">Consultar</cm-action>
          </form>
          <cm-load-state [loading]="history.loading()" [failed]="history.failed()">
            <div class="stacked-list">
            @for (row of history.data(); track row.id) {
              <article><div><strong>{{ row.appointmentDate | clinicDate }} · {{ row.startTime | clockTime }}</strong><cm-status [status]="row.status" /></div>
                <div class="row-actions"><a class="btn secondary" [routerLink]="['/consultations', row.id]">Abrir consulta</a>
                  <cm-action icon="lucideArrowDownToLine" [busy]="actions.busy('prescription:' + row.id)" (pressed)="prescription(row.id)">Receta PDF</cm-action></div>
              </article>
            } @empty { <cm-empty title="No hay consultas en el periodo" icon="lucideFileText" /> }
            </div>
          </cm-load-state>
        </div>
      </cm-modal>
    }
  `,
})
export class PatientsPage implements OnInit {
  private readonly api = inject(ClinicApi);
  protected readonly auth = inject(AuthService);
  protected readonly actions = inject(Actions);
  private readonly toast = inject(ToastService);
  protected readonly editable = computed(() => canCashier(this.auth.role()));
  protected readonly list = new ViewData<PatientDto[]>([]);
  protected readonly users = new ViewData<UserDto[]>([]);
  protected readonly history = new ViewData<AppointmentDto[]>([]);
  protected readonly page = signal(1);
  protected readonly editing = signal(false);
  protected readonly historyPatient = signal<PatientDto | null>(null);
  protected readonly today = clinicDate();
  protected readonly initials = initials;
  protected readonly genderNames = genders;
  protected readonly genderOptions = Object.keys(genders) as Gender[];
  protected search = '';
  protected editId: string | null = null;
  protected userId = '';
  protected form = { ...blank };
  protected historyFrom = addDays(this.today, -92);
  protected historyTo = this.today;

  ngOnInit() { this.goTo(1); }
  goTo(page: number) {
    this.page.set(page);
    const search = this.search.trim();
    void this.list.load(() => value(this.api.patients(search, page)), true);
  }

  edit(patient: PatientDto | null) {
    this.editId = patient?.id ?? null;
    this.userId = patient?.userId ?? '';
    this.form = patient ? {
      fullName: patient.fullName, birthDate: patient.birthDate, gender: patient.gender, phone: patient.phone,
      whatsAppPhone: patient.whatsAppPhone, email: patient.email, allergies: patient.allergies, emergencyContact: patient.emergencyContact,
    } : { ...blank };
    if (!patient && this.auth.role() === 'Admin') {
      void this.users.load(async () => {
        const [users, patients] = await Promise.all([allPages(page => this.api.users(page)), allPages(page => this.api.patients('', page))]);
        const linked = new Set(patients.map(row => row.userId));
        return users.filter(user => user.role === 'Patient' && user.isActive && !linked.has(user.id));
      }, true);
    }
    this.editing.set(true);
  }

  save() {
    if (!this.form.fullName.trim() || !this.form.birthDate || !this.form.phone.trim()) return;
    void this.actions.run('patient', async () => {
      const row = this.form;
      await value(this.api.savePatient(this.editId, { userId: this.auth.role() === 'Admin' ? nullable(this.userId) : null,
        details: { ...row, fullName: row.fullName.trim(), phone: row.phone.trim(), whatsAppPhone: nullable(row.whatsAppPhone),
          email: nullable(row.email), allergies: nullable(row.allergies), emergencyContact: nullable(row.emergencyContact) } }));
      this.toast.success('Paciente guardado.');
      this.editing.set(false);
      this.goTo(this.page());
    });
  }

  openHistory(patient: PatientDto) {
    this.historyPatient.set(patient);
    this.historyFrom = addDays(this.today, -92);
    this.historyTo = this.today;
    this.loadHistory();
  }

  closeHistory() { this.historyPatient.set(null); this.history.reset(); }

  loadHistory() {
    const patient = this.historyPatient();
    if (!patient) return;
    const filter = { from: this.historyFrom, to: this.historyTo };
    const days = dayCount(filter.from, filter.to);
    if (!Number.isFinite(days) || days < 1 || days > 93) {
      this.toast.error('Elige un rango válido de hasta 93 días.');
      return;
    }
    void this.history.load(async () => (await allPages(page => this.api.appointments(filter, page)))
      .filter(row => row.patientId === patient.id && (row.status === 'Completed' || row.status === 'InConsultation')).reverse(), true);
  }

  prescription(id: string) { void this.actions.run(`prescription:${id}`, () => saveFile(this.api.prescription(id), `receta-${id}.pdf`)); }
}
