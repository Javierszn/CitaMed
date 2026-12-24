import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { NgIcon } from '@ng-icons/core';
import { AuthService } from '../../core/auth.service';
import { MemberState } from '../../core/member-state';
import { roleLabel } from '../../core/access';
import { allPages, ClinicApi } from '../../core/clinic-api';
import { CreateUserRequest, DoctorDto, DoctorSettings, OrganizationRequest, Role, ScheduleEntry, ServiceDto, ServiceRequest, UserDto } from '../../core/contracts';
import { MxnPipe } from '../../shared/dates';
import { dayNames, nullable, weekdays } from '../../shared/presentation';
import { Actions, ViewData, value } from '../../shared/state';
import { ToastService } from '../../shared/toast.service';
import { ActionButton, ConfirmDialog, EmptyState, LoadState, Modal, Paginator } from '../../shared/ui';

type Tab = 'doctors' | 'services' | 'users' | 'organization';
const tabs: readonly { key: Tab; name: string }[] = [
  { key: 'doctors', name: 'Doctores y horarios' }, { key: 'services', name: 'Servicios' }, { key: 'users', name: 'Usuarios' },
  { key: 'organization', name: 'Clínica' },
];
const doctorDefaults: DoctorSettings = {
  specialty: '', professionalLicense: '', defaultSlotMinutes: 30, consultationFee: 0, colorHex: '#0b746e', isActive: true,
};
const serviceDefaults: ServiceRequest = { name: '', price: 0, isActive: true };
const userDefaults: CreateUserRequest = { fullName: '', email: '', password: '', role: 'Receptionist' };
const clinicDefaults: OrganizationRequest = { name: '', clinicAddress: '', phone: '', whatsAppPhone: '' };

@Component({
  imports: [FormsModule, RouterLink, NgIcon, MxnPipe, ActionButton, ConfirmDialog, EmptyState, LoadState, Modal, Paginator],
  providers: [Actions],
  template: `
    <div class="page-heading"><div><h1>Administración</h1><p>Configura la clínica, el personal y el catálogo de servicios.</p></div>
      <a class="btn secondary" routerLink="/audit"><ng-icon name="lucideClipboardList" /> Ver auditoría</a>
    </div>
    <section class="panel">
      <header class="panel-head"><div class="segmented" aria-label="Configuración">
        @for (item of tabs; track item.key) { <button type="button" [class.active]="tab() === item.key" [attr.aria-pressed]="tab() === item.key" (click)="select(item.key)">{{ item.name }}</button> }
      </div></header>
      @switch (tab()) {
        @case ('doctors') {
          <div class="panel-head inset"><div><h2>Doctores</h2><p>Perfiles, duración de turnos y jornadas de atención.</p></div>
            <cm-action variant="primary" icon="lucidePlus" (pressed)="editDoctor(null)">Nuevo doctor</cm-action></div>
          <cm-load-state [loading]="doctors.loading()" [failed]="doctors.failed()">
            @if (doctors.data().length) {
              <div class="table-wrap"><table class="data-table">
                <thead><tr><th scope="col">Doctor</th><th scope="col">Especialidad</th><th scope="col">Cédula</th><th scope="col">Turno</th><th scope="col">Consulta</th><th scope="col">Estado</th><th scope="col">Acciones</th></tr></thead>
                <tbody>@for (doctor of doctors.data(); track doctor.id) {
                  <tr><td><span class="person"><i class="swatch" [style.background-color]="doctor.colorHex"></i><strong>{{ doctor.fullName }}</strong></span></td>
                    <td>{{ doctor.specialty }}</td><td>{{ doctor.professionalLicense }}</td><td>{{ doctor.defaultSlotMinutes }} min</td>
                    <td>{{ doctor.consultationFee | mxn }}</td><td><span class="activity-badge" [class.on]="doctor.isActive">{{ doctor.isActive ? 'Activo' : 'Inactivo' }}</span></td>
                    <td><div class="row-actions">
                      <cm-action variant="quiet" (pressed)="editDoctor(doctor)">Editar</cm-action>
                      <cm-action icon="lucideCalendarDays" (pressed)="openSchedule(doctor)">Horarios</cm-action>
                    </div></td>
                  </tr>
                }</tbody>
              </table></div>
            } @else { <cm-empty title="No hay doctores registrados" icon="lucideStethoscope" /> }
          </cm-load-state>
        }
        @case ('services') {
          <div class="panel-head inset"><div><h2>Catálogo de servicios</h2><p>Define los conceptos y precios que usa caja.</p></div>
            <cm-action variant="primary" icon="lucidePlus" (pressed)="editService(null)">Nuevo servicio</cm-action></div>
          <cm-load-state [loading]="services.loading()" [failed]="services.failed()">
            @if (services.data().length) {
              <div class="table-wrap"><table class="data-table"><thead><tr><th scope="col">Servicio</th><th scope="col">Precio</th><th scope="col">Estado</th><th scope="col">Acciones</th></tr></thead>
                <tbody>@for (service of services.data(); track service.id) {
                  <tr><td><strong>{{ service.name }}</strong></td><td>{{ service.price | mxn }}</td>
                    <td><span class="activity-badge" [class.on]="service.isActive">{{ service.isActive ? 'Activo' : 'Inactivo' }}</span></td>
                    <td><cm-action variant="quiet" (pressed)="editService(service)">Editar</cm-action></td></tr>
                }</tbody>
              </table></div>
            } @else { <cm-empty title="No hay servicios registrados" icon="lucideClipboardList" /> }
          </cm-load-state>
        }
        @case ('users') {
          <div class="panel-head inset"><div><h2>Usuarios</h2><p>Crea cuentas de personal y de acceso al portal.</p></div>
            <cm-action variant="primary" icon="lucidePlus" (pressed)="openUser()">Nuevo usuario</cm-action></div>
          <cm-load-state [loading]="users.loading()" [failed]="users.failed()">
            @if (users.data().length) {
              <div class="table-wrap"><table class="data-table"><thead><tr><th scope="col">Nombre</th><th scope="col">Correo</th><th scope="col">Rol</th><th scope="col">Estado</th><th scope="col">Acciones</th></tr></thead>
                <tbody>@for (user of users.data(); track user.id) {
                  <tr><td><strong>{{ user.fullName }}</strong></td><td>{{ user.email }}</td><td>{{ roleNames[user.role] }}</td>
                    <td><span class="activity-badge" [class.on]="user.isActive">{{ user.isActive ? 'Activo' : 'Inactivo' }}</span></td>
                    <td>@if (user.isActive && user.id !== auth.session()?.userId) { <cm-action variant="quiet" (pressed)="deactivation.set(user)">Desactivar</cm-action> }</td></tr>
                }</tbody>
              </table></div>
            } @else { <cm-empty title="No hay usuarios en esta página" icon="lucideUsers" /> }
          </cm-load-state>
        }
        @case ('organization') {
          <cm-load-state [loading]="organization.loading()" [failed]="organization.failed()">
            @if (organization.data()) {
              <div class="section-pad"><h2>Datos de la clínica</h2>
                <form class="form-stack" #clinicForm="ngForm" (ngSubmit)="saveOrganization()">
                  <div class="form-grid">
                    <label>Nombre <input name="name" [(ngModel)]="clinicFormData.name" maxlength="160" required></label>
                    <label>Dirección <input name="address" [(ngModel)]="clinicFormData.clinicAddress" maxlength="300" required></label>
                    <label>Teléfono <input name="phone" type="tel" [(ngModel)]="clinicFormData.phone" maxlength="32" required></label>
                    <label>WhatsApp <input name="whatsAppPhone" type="tel" [(ngModel)]="clinicFormData.whatsAppPhone" maxlength="32"></label>
                  </div>
                  <div class="modal-actions"><cm-action type="submit" variant="primary" [disabled]="clinicForm.invalid === true" [busy]="actions.busy('organization')">Guardar clínica</cm-action></div>
                </form>
              </div>
            }
          </cm-load-state>
        }
      }
      @if (tab() !== 'organization') { <cm-pagination [page]="page()" [count]="count()" [busy]="loading()" (change)="goTo($event)" /> }
    </section>

    @if (doctorDialog()) {
      <cm-modal [title]="doctorEdit ? 'Editar doctor' : 'Nuevo doctor'" [locked]="actions.busy('doctor')" [wide]="true" (closed)="doctorDialog.set(false)">
        <form class="form-stack" #doctorForm="ngForm" (ngSubmit)="saveDoctor()">
          @if (!doctorEdit) {
            <label>Usuario médico <select name="user" [(ngModel)]="doctorUser" required>
              <option value="">Selecciona un usuario de tipo Doctor</option>
              @for (user of doctorUsers.data(); track user.id) { <option [value]="user.id">{{ user.fullName }}</option> }
            </select></label>
            @if (!doctorUsers.loading() && !doctorUsers.data().length) { <p class="notice">Crea primero una cuenta activa de tipo Doctor en Usuarios.</p> }
          }
          <div class="form-grid">
            <label>Especialidad <input name="specialty" [(ngModel)]="doctorSettings.specialty" maxlength="120" required></label>
            <label>Cédula profesional <input name="license" [(ngModel)]="doctorSettings.professionalLicense" maxlength="32" required></label>
            <label>Duración del turno (min) <input name="minutes" type="number" [(ngModel)]="doctorSettings.defaultSlotMinutes" min="5" max="240" step="1" required></label>
            <label>Consulta (MXN) <input name="fee" type="number" [(ngModel)]="doctorSettings.consultationFee" min="0" step="0.01" required></label>
            <label>Color <input name="color" type="color" [(ngModel)]="doctorSettings.colorHex" required></label>
            <label class="check-label"><input name="active" type="checkbox" [(ngModel)]="doctorSettings.isActive"> Perfil activo</label>
          </div>
          <div class="modal-actions"><cm-action [disabled]="actions.busy('doctor')" (pressed)="doctorDialog.set(false)">Volver</cm-action>
            <cm-action type="submit" variant="primary" [disabled]="doctorForm.invalid === true" [busy]="actions.busy('doctor')">Guardar doctor</cm-action></div>
        </form>
      </cm-modal>
    }

    @if (scheduleDoctor(); as doctor) {
      <cm-modal title="Horario de atención" [detail]="doctor.fullName" [wide]="true" [locked]="actions.busy('schedule')" (closed)="scheduleDoctor.set(null)">
        <cm-load-state [loading]="schedule.loading()" [failed]="schedule.failed()">
          <form class="form-stack" #scheduleForm="ngForm" (ngSubmit)="saveSchedule(doctor.id)">
            @for (row of schedule.data(); track row; let i = $index) {
              <fieldset class="subpanel"><legend>Jornada {{ i + 1 }}</legend>
                <div class="form-grid">
                  <label>Día <select [name]="'day' + i" [(ngModel)]="row.dayOfWeek">
                    @for (day of weekdays; track day) { <option [value]="day">{{ dayNames[day] }}</option> }
                  </select></label>
                  <label>Inicio <input type="time" step="1" [name]="'start' + i" [(ngModel)]="row.startTime" required></label>
                  <label>Fin <input type="time" step="1" [name]="'end' + i" [(ngModel)]="row.endTime" required></label>
                  <label>Inicio del descanso <input type="time" step="1" [name]="'breakStart' + i" [(ngModel)]="row.breakStart"></label>
                  <label>Fin del descanso <input type="time" step="1" [name]="'breakEnd' + i" [(ngModel)]="row.breakEnd"></label>
                  <div class="self-end pb-1"><cm-action icon="lucideTrash2" variant="quiet" (pressed)="removeSchedule(i)">Quitar jornada</cm-action></div>
                </div>
              </fieldset>
            } @empty { <p class="muted">Sin jornadas. Agrega un horario para habilitar reservas.</p> }
            <div class="section-heading">
              <cm-action icon="lucidePlus" [disabled]="schedule.data().length >= 21 || actions.busy('schedule')" (pressed)="addSchedule()">Agregar jornada</cm-action>
              <cm-action type="submit" variant="primary" [busy]="actions.busy('schedule')" [disabled]="scheduleForm.invalid === true">Guardar horario</cm-action>
            </div>
          </form>
        </cm-load-state>
      </cm-modal>
    }

    @if (serviceDialog()) {
      <cm-modal [title]="serviceEdit ? 'Editar servicio' : 'Nuevo servicio'" [locked]="actions.busy('service')" (closed)="serviceDialog.set(false)">
        <form class="form-stack" #serviceForm="ngForm" (ngSubmit)="saveService()">
          <label>Nombre <input name="name" [(ngModel)]="serviceSettings.name" maxlength="160" required></label>
          <label>Precio (MXN) <input name="price" type="number" [(ngModel)]="serviceSettings.price" min="0" step="0.01" required></label>
          <label class="check-label"><input type="checkbox" name="active" [(ngModel)]="serviceSettings.isActive"> Servicio activo</label>
          <div class="modal-actions"><cm-action [disabled]="actions.busy('service')" (pressed)="serviceDialog.set(false)">Volver</cm-action>
            <cm-action type="submit" variant="primary" [disabled]="serviceForm.invalid === true" [busy]="actions.busy('service')">Guardar servicio</cm-action></div>
        </form>
      </cm-modal>
    }

    @if (userDialog()) {
      <cm-modal title="Nuevo usuario" [locked]="actions.busy('user')" (closed)="userDialog.set(false)">
        <form class="form-stack" #userForm="ngForm" (ngSubmit)="saveUser()">
          <label>Nombre completo <input name="name" [(ngModel)]="userSettings.fullName" maxlength="160" required></label>
          <label>Correo electrónico <input name="email" type="email" [(ngModel)]="userSettings.email" maxlength="254" email required></label>
          <label>Contraseña <input name="password" type="password" [(ngModel)]="userSettings.password" autocomplete="new-password" minlength="12" maxlength="72" required></label>
          <label>Rol <select name="role" [(ngModel)]="userSettings.role">
            @for (role of roles; track role) { <option [value]="role">{{ roleNames[role] }}</option> }
          </select></label>
          <div class="modal-actions"><cm-action [disabled]="actions.busy('user')" (pressed)="userDialog.set(false)">Volver</cm-action>
            <cm-action type="submit" variant="primary" [disabled]="userForm.invalid === true" [busy]="actions.busy('user')">Crear usuario</cm-action></div>
        </form>
      </cm-modal>
    }
    @if (deactivation(); as user) {
      <cm-confirm title="Desactivar cuenta" [detail]="'Se revocarán las sesiones de ' + user.fullName + '.'" label="Desactivar"
        [busy]="actions.busy('deactivate')" (dismiss)="deactivation.set(null)" (accept)="deactivate(user.id)" />
    }
  `,
})
export class AdminPage implements OnInit {
  private readonly api = inject(ClinicApi);
  private readonly member = inject(MemberState);
  private readonly toast = inject(ToastService);
  protected readonly auth = inject(AuthService);
  protected readonly actions = inject(Actions);
  protected readonly tabs = tabs;
  protected readonly weekdays = weekdays;
  protected readonly dayNames = dayNames;
  protected readonly roleNames = roleLabel;
  protected readonly roles = Object.keys(roleLabel) as Role[];
  protected readonly tab = signal<Tab>('doctors');
  protected readonly page = signal(1);
  protected readonly doctors = new ViewData<DoctorDto[]>([]);
  protected readonly services = new ViewData<ServiceDto[]>([]);
  protected readonly users = new ViewData<UserDto[]>([]);
  protected readonly organization = new ViewData<OrganizationRequest | null>(null);
  protected readonly schedule = new ViewData<ScheduleEntry[]>([]);
  protected readonly doctorUsers = new ViewData<UserDto[]>([]);
  protected readonly doctorDialog = signal(false);
  protected readonly scheduleDoctor = signal<DoctorDto | null>(null);
  protected readonly serviceDialog = signal(false);
  protected readonly userDialog = signal(false);
  protected readonly deactivation = signal<UserDto | null>(null);
  protected readonly activeList = computed(() => this.tab() === 'doctors' ? this.doctors : this.tab() === 'services' ? this.services : this.users);
  protected readonly count = computed(() => this.activeList().data().length);
  protected readonly loading = computed(() => this.activeList().loading());
  protected clinicFormData = { ...clinicDefaults };
  protected doctorEdit: DoctorDto | null = null;
  protected doctorSettings = { ...doctorDefaults };
  protected doctorUser = '';
  protected serviceEdit: ServiceDto | null = null;
  protected serviceSettings = { ...serviceDefaults };
  protected userSettings = { ...userDefaults };

  ngOnInit() { this.goTo(1); }
  select(tab: Tab) { this.tab.set(tab); this.goTo(1); }
  goTo(page: number) {
    this.page.set(page);
    switch (this.tab()) {
      case 'doctors': void this.doctors.load(() => value(this.api.doctors(page)), true); break;
      case 'services': void this.services.load(() => value(this.api.services(page)), true); break;
      case 'users': void this.users.load(() => value(this.api.users(page)), true); break;
      case 'organization':
        void this.organization.load(async () => {
          const { name, clinicAddress, phone, whatsAppPhone } = await value(this.api.organization());
          this.clinicFormData = { name, clinicAddress, phone, whatsAppPhone };
          return this.clinicFormData;
        }, true);
        break;
    }
  }

  editDoctor(doctor: DoctorDto | null) {
    this.doctorEdit = doctor;
    this.doctorSettings = doctor ? {
      specialty: doctor.specialty, professionalLicense: doctor.professionalLicense, defaultSlotMinutes: doctor.defaultSlotMinutes,
      consultationFee: doctor.consultationFee, colorHex: doctor.colorHex, isActive: doctor.isActive,
    } : { ...doctorDefaults };
    this.doctorUser = '';
    if (!doctor) void this.doctorUsers.load(async () => {
      const [users, doctors] = await Promise.all([allPages(page => this.api.users(page)), allPages(page => this.api.doctors(page))]);
      const used = new Set(doctors.map(row => row.userId));
      return users.filter(row => row.role === 'Doctor' && row.isActive && !used.has(row.id));
    }, true);
    this.doctorDialog.set(true);
  }

  saveDoctor() {
    if (!this.doctorEdit && !this.doctorUser) return;
    void this.actions.run('doctor', async () => {
      const settings = this.doctorSettings;
      await value(this.doctorEdit ? this.api.updateDoctor(this.doctorEdit.id, settings) : this.api.createDoctor({ userId: this.doctorUser, settings }));
      this.doctorDialog.set(false);
      this.updated('Perfil médico guardado.');
    });
  }

  openSchedule(doctor: DoctorDto) {
    this.scheduleDoctor.set(doctor);
    void this.schedule.load(() => value(this.api.schedule(doctor.id)), true);
  }
  addSchedule() {
    this.schedule.data.update(rows => [...rows, { dayOfWeek: 'Monday', startTime: '09:00:00', endTime: '17:00:00', breakStart: null, breakEnd: null }]);
  }
  removeSchedule(index: number) { this.schedule.data.update(rows => rows.filter((_, i) => i !== index)); }

  saveSchedule(id: string) {
    const time = (input: string) => input.length === 5 ? `${input}:00` : input;
    const entries = this.schedule.data().map(row => ({ ...row, startTime: time(row.startTime), endTime: time(row.endTime),
      breakStart: row.breakStart ? time(row.breakStart) : null, breakEnd: row.breakEnd ? time(row.breakEnd) : null }));
    if (entries.some(row => row.startTime >= row.endTime || Boolean(row.breakStart) !== Boolean(row.breakEnd))) {
      this.toast.error('Revisa el inicio, el fin y ambas horas del descanso.');
      return;
    }
    void this.actions.run('schedule', async () => {
      await value(this.api.saveSchedule(id, { entries }));
      this.scheduleDoctor.set(null);
      this.toast.success('Horario guardado.');
    });
  }

  editService(service: ServiceDto | null) {
    this.serviceEdit = service;
    this.serviceSettings = service ? { name: service.name, price: service.price, isActive: service.isActive } : { ...serviceDefaults };
    this.serviceDialog.set(true);
  }
  saveService() {
    void this.actions.run('service', async () => {
      await value(this.api.saveService(this.serviceEdit?.id ?? null, this.serviceSettings));
      this.serviceDialog.set(false);
      this.updated('Servicio guardado.');
    });
  }
  openUser() { this.userSettings = { ...userDefaults }; this.userDialog.set(true); }
  saveUser() {
    void this.actions.run('user', async () => {
      await value(this.api.createUser(this.userSettings));
      this.userDialog.set(false);
      this.updated('Usuario creado.');
    });
  }
  deactivate(id: string) {
    void this.actions.run('deactivate', async () => {
      await value(this.api.deactivateUser(id));
      this.deactivation.set(null);
      this.updated('Cuenta desactivada.');
    });
  }
  saveOrganization() {
    void this.actions.run('organization', async () => {
      await value(this.api.updateOrganization({ ...this.clinicFormData, whatsAppPhone: nullable(this.clinicFormData.whatsAppPhone) }));
      await this.member.refresh();
      this.toast.success('Datos de la clínica guardados.');
    });
  }
  private updated(message: string) { this.toast.success(message); this.goTo(this.page()); }
}
