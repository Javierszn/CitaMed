import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { canCashier } from '../../core/access';
import { AuthService } from '../../core/auth.service';
import { allPages, ClinicApi } from '../../core/clinic-api';
import { AppointmentDto, CashSummary, ChargeDto, DateFilter, DoctorDto, PatientDto, PaymentMethod, ServiceDto } from '../../core/contracts';
import { ClinicDatePipe, ClockTimePipe, MxnPipe, addDays, clinicDate, dayCount } from '../../shared/dates';
import { methods, nullable, paymentNames } from '../../shared/presentation';
import { Actions, ViewData, saveFile, value } from '../../shared/state';
import { ToastService } from '../../shared/toast.service';
import { ActionButton, ConfirmDialog, EmptyState, LoadState, Modal, Paginator, StatusBadge } from '../../shared/ui';

type Preset = 'today' | 'yesterday' | 'month' | 'custom';
type ChargeMode = 'appointment' | 'service' | 'manual';
const presets: readonly { key: Preset; label: string }[] = [
  { key: 'today', label: 'Hoy' }, { key: 'yesterday', label: 'Ayer' },
  { key: 'month', label: 'Este mes' }, { key: 'custom', label: 'Rango personalizado' },
];

@Component({
  imports: [FormsModule, ClinicDatePipe, ClockTimePipe, MxnPipe, ActionButton, ConfirmDialog, EmptyState, LoadState, Modal, Paginator, StatusBadge],
  providers: [Actions],
  template: `
    <div class="page-heading"><div><h1>{{ cashier() ? 'Caja y corte diario' : 'Mis ingresos' }}</h1><p>Pagos registrados por fecha, doctor y método.</p></div>
      @if (cashier()) { <cm-action icon="lucidePlus" variant="primary" (pressed)="openCharge()">Registrar cobro</cm-action> }
    </div>
    <section class="panel section-pad">
      <form class="form-stack" (ngSubmit)="apply()">
        <div class="segmented" aria-label="Periodo del corte">
          @for (item of presets; track item.key) {
            <button type="button" [class.active]="preset() === item.key" [attr.aria-pressed]="preset() === item.key"
              [attr.aria-busy]="actions.busy('preset:' + item.key)" [disabled]="actions.busy('preset:' + item.key)" (click)="selectPreset(item.key)">
              @if (actions.busy('preset:' + item.key)) { <span class="spinner" aria-hidden="true"></span> }
              {{ item.label }}
            </button>
          }
        </div>
        <div class="filters">
          @if (preset() === 'custom') {
            <label>Desde <input type="date" name="from" [(ngModel)]="from" required></label>
            <label>Hasta <input type="date" name="to" [(ngModel)]="to" required></label>
          }
          @if (cashier()) {
            <label>Doctor <select name="doctor" [(ngModel)]="filterDoctor" (ngModelChange)="filterChanged()">
              <option value="">Todos los doctores</option>
              @for (doctor of doctors.data(); track doctor.id) { <option [value]="doctor.id">{{ doctor.fullName }}</option> }
            </select></label>
          }
          <cm-action type="submit" icon="lucideRefreshCw" [busy]="actions.busy('apply')">Aplicar filtros</cm-action>
        </div>
      </form>
    </section>
    <cm-load-state [loading]="summary.loading()" [failed]="summary.failed()">
      @if (summary.data(); as report) {
        <section class="panel cash-cut">
          <header class="panel-head"><div><h2>Corte del periodo</h2><p>{{ report.from | clinicDate }} @if (report.from !== report.to) { – {{ report.to | clinicDate }} }</p></div>
            <div class="heading-actions">
              <cm-action icon="lucideArrowDownToLine" [busy]="actions.busy('csv')" (pressed)="export('csv')">CSV</cm-action>
              <cm-action icon="lucideArrowDownToLine" [busy]="actions.busy('xlsx')" (pressed)="export('xlsx')">Excel</cm-action>
              <cm-action icon="lucideArrowDownToLine" [busy]="actions.busy('pdf')" (pressed)="export('pdf')">PDF</cm-action>
            </div>
          </header>
          <div class="cash-balance">
            <div class="cash-total">
              <span>Total cobrado · MXN</span>
              <strong class="tabular">{{ report.total | mxn }}</strong>
              <span>{{ report.count === 1 ? '1 pago registrado' : report.count + ' pagos registrados' }}</span>
            </div>
            <dl class="cash-methods" aria-label="Totales por método de pago">
              @for (method of report.byMethod; track method.method) {
                <div>
                  <dt>{{ paymentNames[method.method] }} <small>{{ method.count === 1 ? '1 pago' : method.count + ' pagos' }}</small></dt>
                  <dd class="tabular">{{ method.amount | mxn }}</dd>
                </div>
              }
            </dl>
          </div>
          <div class="panel-head inset"><h3>Pagos por doctor</h3></div>
          @if (report.byDoctor.length) {
            <div class="table-wrap"><table class="data-table cash-doctor-table">
              <thead><tr><th scope="col">Doctor</th><th scope="col">Pagos</th><th scope="col">Efectivo</th><th scope="col">Tarjeta</th><th scope="col">Transferencia</th><th scope="col">Total</th></tr></thead>
              <tbody>@for (row of report.byDoctor; track row.doctorId) {
                <tr><td><strong>{{ row.doctor }}</strong></td><td><span class="cash-cell-label" aria-hidden="true">Pagos</span>{{ row.count }}</td>
                  @for (method of row.byMethod; track method.method) {
                    <td class="tabular"><span class="cash-cell-label" aria-hidden="true">{{ paymentNames[method.method] }}</span>{{ method.amount | mxn }}</td>
                  }
                  <td class="tabular"><span class="cash-cell-label" aria-hidden="true">Total</span><strong>{{ row.amount | mxn }}</strong></td></tr>
              }</tbody>
            </table></div>
          } @else { <cm-empty title="No hay pagos en este periodo" icon="lucideWallet" /> }
        </section>
      }
    </cm-load-state>
    <section class="panel stack-gap">
      <header class="panel-head"><div><h2>Historial de cargos</h2><p>Cargos y recibos de todos los periodos.</p></div>
        <cm-action icon="lucideRefreshCw" [busy]="actions.busy('charges')" (pressed)="refreshCharges()">Actualizar</cm-action></header>
      <cm-load-state [loading]="charges.loading()" [failed]="charges.failed()">
        @if (charges.data().length) {
          <div class="table-wrap"><table class="data-table cash-charge-table">
            <thead><tr><th scope="col">Concepto</th><th scope="col">Importe</th><th scope="col">Método</th><th scope="col">Fecha de pago</th><th scope="col">Estado</th><th scope="col">Acciones</th></tr></thead>
            <tbody>@for (row of charges.data(); track row.id) {
              <tr><td><strong>{{ row.concept }}</strong>@if (row.reference) { <small class="cell-note">{{ row.reference }}</small> }</td>
                <td class="tabular"><strong>{{ row.amount | mxn }}</strong></td>
                <td><span class="cash-cell-label" aria-hidden="true">Método</span>{{ row.method ? paymentNames[row.method] : '—' }}</td>
                <td><span class="cash-cell-label" aria-hidden="true">Fecha de pago</span>{{ row.paidAt | clinicDate:'datetime' }}</td><td><cm-status [status]="row.status" /></td>
                <td><div class="row-actions">
                  @if (row.status === 'Paid') { <cm-action icon="lucideArrowDownToLine" [busy]="actions.busy('receipt:' + row.id)" (pressed)="receipt(row.id)">Recibo PDF</cm-action> }
                  @if (cashier() && row.status === 'Pending') {
                    <cm-action variant="primary" (pressed)="openPay(row)">Cobrar</cm-action>
                    <cm-action variant="quiet" (pressed)="cancelled.set(row)">Cancelar</cm-action>
                  }
                </div></td>
              </tr>
            }</tbody>
          </table></div>
        } @else { <cm-empty title="Sin cargos registrados" icon="lucideBanknote" /> }
      </cm-load-state>
      <cm-pagination [page]="chargePage()" [count]="charges.data().length" [busy]="charges.loading()" (change)="goTo($event)" />
    </section>
    @if (creating()) {
      <cm-modal title="Registrar cobro" [wide]="true" [locked]="actions.busy('create')" (closed)="creating.set(false)">
        <form class="form-stack" #chargeForm="ngForm" (ngSubmit)="create()">
          <div class="form-grid">
            <label>Concepto de cobro <select name="mode" [(ngModel)]="mode">
              <option value="appointment">Consulta de una cita</option><option value="service">Servicio del catálogo</option><option value="manual">Otro concepto</option>
            </select></label>
            @if (mode === 'service') {
              <label>Servicio <select name="service" [(ngModel)]="serviceId" required><option value="">Selecciona un servicio</option>
                @for (service of services.data(); track service.id) { <option [value]="service.id">{{ service.name }} · {{ service.price | mxn }}</option> }
              </select></label>
              <label class="check-label"><input type="checkbox" name="linkAppointment" [(ngModel)]="serviceLinked"> Vincular a una cita</label>
            }
            @if (usesAppointment()) {
              <label>Fecha de la cita <input type="date" name="appointmentDate" [(ngModel)]="chargeDate" (ngModelChange)="loadAppointments()" required></label>
              <label class="full-width">Cita <select name="appointment" [(ngModel)]="appointmentId" [disabled]="appointments.loading()" required>
                <option value="">Selecciona una cita</option>
                @for (row of appointments.data(); track row.id) {
                  <option [value]="row.id">{{ row.startTime | clockTime }} · {{ patientNames().get(row.patientId) || 'Paciente' }} · {{ doctorNames().get(row.doctorId) || 'Doctor' }}</option>
                }
              </select></label>
            } @else {
              <label>Doctor <select name="chargeDoctor" [(ngModel)]="doctorId" required><option value="">Selecciona un doctor</option>
                @for (doctor of doctors.data(); track doctor.id) { <option [value]="doctor.id">{{ doctor.fullName }}</option> }
              </select></label>
              <label>Paciente <select name="chargePatient" [(ngModel)]="patientId" required><option value="">Selecciona un paciente</option>
                @for (patient of patients.data(); track patient.id) { <option [value]="patient.id">{{ patient.fullName }}</option> }
              </select></label>
              @if (mode === 'manual') {
                <label>Concepto <input name="concept" [(ngModel)]="concept" maxlength="200" required></label>
                <label>Importe (MXN) <input type="number" name="amount" [(ngModel)]="amount" min="0.01" step="0.01" required></label>
              }
            }
            <label>Método <select name="method" [(ngModel)]="method"><option value="">Dejar pendiente</option>
              @for (method of methods; track method) { <option [value]="method">{{ paymentNames[method] }}</option> }
            </select></label>
            @if (method) { <label>Referencia <input name="reference" [(ngModel)]="reference" maxlength="160" placeholder="Opcional"></label> }
          </div>
          <div class="modal-actions"><cm-action [disabled]="actions.busy('create')" (pressed)="creating.set(false)">Volver</cm-action>
            <cm-action type="submit" variant="primary" [busy]="actions.busy('create')" [disabled]="chargeForm.invalid === true || (usesAppointment() && !appointmentId)">{{ method ? 'Registrar pago' : 'Crear cargo' }}</cm-action>
          </div>
        </form>
      </cm-modal>
    }
    @if (paying(); as row) {
      <cm-modal title="Cobrar cargo pendiente" [detail]="row.concept + ' · ' + (row.amount | mxn)" [locked]="actions.busy('pay')" (closed)="paying.set(null)">
        <form class="form-stack" (ngSubmit)="pay(row)">
          <label>Método de pago <select name="method" [(ngModel)]="method" required><option value="">Selecciona un método</option>
            @for (method of methods; track method) { <option [value]="method">{{ paymentNames[method] }}</option> }
          </select></label>
          <label>Referencia <input name="reference" [(ngModel)]="reference" maxlength="160" placeholder="Opcional"></label>
          <div class="modal-actions"><cm-action [disabled]="actions.busy('pay')" (pressed)="paying.set(null)">Volver</cm-action>
          <cm-action type="submit" variant="primary" [disabled]="!method" [busy]="actions.busy('pay')">Registrar pago</cm-action></div>
        </form>
      </cm-modal>
    }
    @if (cancelled(); as row) {
      <cm-confirm title="Cancelar cargo" [detail]="row.concept + ' · ' + (row.amount | mxn)" label="Cancelar cargo"
        [busy]="actions.busy('cancel')" (dismiss)="cancelled.set(null)" (accept)="cancel(row.id)" />
    }
  `,
})
export class CashRegisterPage implements OnInit {
  private readonly api = inject(ClinicApi);
  private readonly auth = inject(AuthService);
  private readonly toast = inject(ToastService);
  protected readonly actions = inject(Actions);
  protected readonly cashier = computed(() => canCashier(this.auth.role()));
  protected readonly summary = new ViewData<CashSummary | null>(null);
  protected readonly charges = new ViewData<ChargeDto[]>([]);
  protected readonly doctors = new ViewData<DoctorDto[]>([]);
  protected readonly patients = new ViewData<PatientDto[]>([]);
  protected readonly appointments = new ViewData<AppointmentDto[]>([]);
  protected readonly services = new ViewData<ServiceDto[]>([]);
  protected readonly patientNames = computed(() => new Map(this.patients.data().map(row => [row.id, row.fullName])));
  protected readonly doctorNames = computed(() => new Map(this.doctors.data().map(row => [row.id, row.fullName])));
  protected readonly preset = signal<Preset>('today');
  protected readonly chargePage = signal(1);
  protected readonly creating = signal(false);
  protected readonly paying = signal<ChargeDto | null>(null);
  protected readonly cancelled = signal<ChargeDto | null>(null);
  protected readonly methods = methods;
  protected readonly paymentNames = paymentNames;
  protected readonly presets = presets;
  protected from = clinicDate();
  protected to = this.from;
  protected filterDoctor = '';
  protected mode: ChargeMode = 'appointment';
  protected appointmentId = '';
  protected chargeDate = this.from;
  protected doctorId = '';
  protected patientId = '';
  protected serviceId = '';
  protected serviceLinked = false;
  protected concept = '';
  protected amount: number | null = null;
  protected method: PaymentMethod | '' = '';
  protected reference = '';
  private applied: DateFilter = { from: this.from, to: this.to };

  ngOnInit() {
    if (this.cashier()) void this.doctors.load(() => allPages(page => this.api.doctors(page)));
    this.apply('');
    void this.goTo(1);
  }

  selectPreset(preset: Preset) {
    this.preset.set(preset);
    if (preset === 'custom') return;
    const today = clinicDate();
    this.to = preset === 'yesterday' ? addDays(today, -1) : today;
    this.from = preset === 'month' ? `${today.slice(0, 7)}-01` : this.to;
    this.apply(`preset:${preset}`);
  }

  filterChanged() { if (this.preset() !== 'custom') this.apply(''); }
  apply(action = 'apply') {
    const days = dayCount(this.from, this.to);
    if (!Number.isFinite(days) || days < 1 || days > 366) {
      this.toast.error('Selecciona un rango válido de hasta 366 días.');
      return;
    }
    this.applied = { from: this.from, to: this.to, doctorId: this.cashier() ? this.filterDoctor : undefined };
    if (action) void this.actions.run(action, () => this.reloadSummary());
    else void this.reloadSummary();
  }
  goTo(page: number) {
    this.chargePage.set(page);
    return this.charges.load(() => value(this.api.charges(undefined, page)), true);
  }

  refreshCharges() { void this.actions.run('charges', () => this.goTo(this.chargePage())); }

  export(format: 'csv' | 'xlsx' | 'pdf') {
    const filter = this.applied;
    void this.actions.run(format, () => saveFile(this.api.cashExport(format, filter), `corte-caja.${format}`));
  }
  receipt(id: string) { void this.actions.run(`receipt:${id}`, () => saveFile(this.api.receipt(id), `recibo-${id}.pdf`)); }

  openCharge() {
    this.mode = 'appointment';
    this.serviceLinked = false;
    this.appointmentId = this.patientId = this.doctorId = this.serviceId = this.concept = this.method = this.reference = '';
    this.amount = null;
    this.chargeDate = clinicDate();
    this.creating.set(true);
    this.loadAppointments();
    void this.patients.load(() => allPages(page => this.api.patients('', page)));
    void this.services.load(async () => (await allPages(page => this.api.services(page))).filter(service => service.isActive));
  }

  loadAppointments() {
    this.appointmentId = '';
    const date = this.chargeDate;
    if (!date) { this.appointments.reset(); return; }
    void this.appointments.load(async () => (await allPages(page => this.api.appointments({ from: date, to: date }, page)))
      .filter(row => row.status !== 'Cancelled' && row.status !== 'NoShow'), true);
  }

  usesAppointment() { return this.mode === 'appointment' || (this.mode === 'service' && this.serviceLinked); }

  create() {
    const appointment = this.usesAppointment();
    const service = this.mode === 'service';
    if (appointment ? !this.appointmentId : !this.patientId || !this.doctorId) return;
    if (service && !this.serviceId) return;
    if (this.mode === 'manual' && (!this.concept.trim() || !this.amount)) return;
    void this.actions.run('create', async () => {
      const created = await value(this.api.createCharge({
        appointmentId: appointment ? this.appointmentId : null,
        patientId: appointment ? null : this.patientId,
        doctorId: appointment ? null : this.doctorId,
        serviceId: service ? this.serviceId : null,
        concept: this.mode === 'manual' ? nullable(this.concept) : null,
        amount: this.mode === 'manual' ? this.amount : null,
        method: this.method || null,
        reference: this.method ? nullable(this.reference) : null,
      }));
      this.creating.set(false);
      this.updated(created.status === 'Paid' ? 'Pago registrado.' : 'Cargo pendiente creado.');
    });
  }

  openPay(row: ChargeDto) { this.method = ''; this.reference = ''; this.paying.set(row); }
  pay(row: ChargeDto) {
    const method = this.method;
    if (!method) return;
    void this.actions.run('pay', async () => {
      await value(this.api.payCharge(row.id, { method, reference: nullable(this.reference) }));
      this.paying.set(null);
      this.updated('Pago registrado.');
    });
  }
  cancel(id: string) {
    void this.actions.run('cancel', async () => {
      await value(this.api.cancelCharge(id));
      this.cancelled.set(null);
      this.updated('Cargo cancelado.');
    });
  }

  private reloadSummary() {
    const filter = this.applied;
    return this.summary.load(() => value(this.api.cashSummary(filter)), true);
  }
  private updated(message: string) { this.toast.success(message); this.reloadSummary(); this.goTo(1); }
}
