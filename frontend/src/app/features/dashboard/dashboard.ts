import { Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { NgIcon } from '@ng-icons/core';
import { AuthService } from '../../core/auth.service';
import { allPages, ClinicApi } from '../../core/clinic-api';
import { DashboardSummary, DateFilter, DoctorDto } from '../../core/contracts';
import { ClinicDatePipe, ClockTimePipe, MxnPipe, addDays, clinicDate, dayCount } from '../../shared/dates';
import { Actions, ViewData, value } from '../../shared/state';
import { ActionButton, EmptyState, KpiCard, LoadState, StatusBadge } from '../../shared/ui';
import { TrendChart } from './trend-chart';

type Range = 'today' | 'week' | 'month' | 'custom';
const presets: readonly { key: Range; label: string }[] = [
  { key: 'today', label: 'Hoy' }, { key: 'week', label: 'Últimos 7 días' }, { key: 'month', label: 'Este mes' },
  { key: 'custom', label: 'Personalizado' },
];
const percentages = new Intl.NumberFormat('es-MX', { maximumFractionDigits: 1 });

@Component({
  imports: [FormsModule, RouterLink, NgIcon, ClinicDatePipe, ClockTimePipe, MxnPipe, ActionButton, EmptyState, KpiCard, LoadState, StatusBadge, TrendChart],
  providers: [Actions],
  template: `
    <div class="page-heading">
      <div><h1>Resumen de la clínica</h1><p>Agenda, asistencia y caja del periodo.</p></div>
      <div class="heading-actions">
        <a class="btn secondary" routerLink="/waiting-room"><ng-icon name="lucideActivity" /> Sala de espera</a>
        <a class="btn primary" routerLink="/appointments"><ng-icon name="lucideCalendarDays" /> Abrir agenda</a>
      </div>
    </div>
    <div class="dashboard-filters">
      <div class="segmented" aria-label="Periodo del resumen">
        @for (item of presets; track item.key) {
          <button type="button" [class.active]="range() === item.key" [attr.aria-pressed]="range() === item.key"
            [attr.aria-busy]="actions.busy('range:' + item.key)" [disabled]="actions.busy('range:' + item.key)" (click)="setRange(item.key)">
            @if (actions.busy('range:' + item.key)) { <span class="spinner" aria-hidden="true"></span> }
            {{ item.label }}
          </button>
        }
      </div>
      <div class="filters">
        @if (auth.role() !== 'Doctor') {
          <label class="sr-only" for="dashboard-doctor">Filtrar por doctor</label>
          <select id="dashboard-doctor" [ngModel]="doctorId" (ngModelChange)="setDoctor($event)">
            <option value="">Todos los doctores</option>
            @for (doctor of doctors.data(); track doctor.id) { <option [value]="doctor.id">{{ doctor.fullName }}</option> }
          </select>
        }
        <cm-action icon="lucideRefreshCw" [busy]="actions.busy('refresh')" (pressed)="refresh()">Actualizar</cm-action>
      </div>
    </div>
    @if (range() === 'custom') {
      <form class="panel panel-filters dashboard-range" (ngSubmit)="applyCustom()">
        <div class="filters">
          <label>Desde <input type="date" name="from" [(ngModel)]="from" min="1900-01-01" max="9998-12-31" required></label>
          <label>Hasta <input type="date" name="to" [(ngModel)]="to" min="1900-01-01" max="9998-12-31" required></label>
          <cm-action type="submit" variant="primary" [busy]="actions.busy('custom')">Aplicar periodo</cm-action>
        </div>
        @if (rangeError()) { <p class="field-error" role="alert">{{ rangeError() }}</p> }
      </form>
    }
    <cm-load-state [loading]="report.loading()" [failed]="report.failed()">
      @if (report.data(); as summary) {
        <div class="dashboard-period">{{ summary.from | clinicDate }} @if (summary.from !== summary.to) { – {{ summary.to | clinicDate }} }</div>
        <div class="kpi-grid dashboard-kpis">
          <cm-kpi label="Citas del periodo" [amount]="summary.totals.appointments" icon="lucideCalendarDays"
            [detail]="summary.totals.completed + ' completadas'" />
          <cm-kpi label="Tasa de asistencia" [amount]="rate(summary.totals.attendanceRate)" icon="lucideCircleCheck" tone="green"
            [detail]="summary.totals.noShow + ' no asistieron · ' + summary.totals.cancelled + ' canceladas'" />
          <cm-kpi label="Ingresos cobrados (MXN)" [amount]="summary.totals.paidAmount | mxn" icon="lucideWallet" tone="blue" />
          <cm-kpi label="Saldo pendiente (MXN)" [amount]="summary.totals.pendingAmount | mxn" icon="lucideClock3" tone="amber"
            [detail]="summary.totals.pendingCount === 1 ? '1 cargo abierto' : summary.totals.pendingCount + ' cargos abiertos'" />
        </div>
        <div class="dashboard-grid">
          <section class="panel section-pad">
            <header><h2>Citas e ingresos</h2><p class="muted">Actividad {{ summary.granularity === 'Day' ? 'por día' : 'por mes' }}</p></header>
            <cm-trend-chart [points]="summary.series" [granularity]="summary.granularity" />
          </section>
          <section class="panel section-pad dashboard-next">
            <header><h2>Próximas citas de hoy</h2><p class="muted">{{ summary.today | clinicDate:'long' }}</p></header>
            <div class="next-list">
              @for (row of summary.upcoming; track row.appointmentId) {
                <article>
                  <time class="tabular">{{ row.startTime | clockTime }}</time>
                  <div><strong>{{ row.patient }}</strong><span>{{ row.doctor }}</span></div>
                  <cm-status [status]="row.status" />
                </article>
              } @empty { <cm-empty icon="lucideCalendarClock" title="No quedan citas programadas para hoy" /> }
            </div>
            <a class="back-link" routerLink="/appointments">Ver agenda <ng-icon name="lucideArrowRight" /></a>
          </section>
        </div>
        <section class="panel dashboard-performance">
          <header class="panel-head"><div><h2>Actividad por doctor</h2><p>Asistencia sobre citas con resultado registrado.</p></div>
            <a class="btn secondary" routerLink="/cash-register"><ng-icon name="lucideWallet" /> Ver caja</a></header>
          @if (summary.byDoctor.length) {
            <div class="table-wrap"><table class="data-table">
              <thead><tr><th scope="col">Doctor</th><th scope="col">Citas</th><th scope="col">Completadas</th><th scope="col">Asistencia</th><th scope="col">Cobrado</th><th scope="col">Pendiente</th></tr></thead>
              <tbody>@for (row of summary.byDoctor; track row.doctorId) {
                <tr><td><strong>{{ row.doctor }}</strong></td><td class="tabular">{{ row.totals.appointments }}</td><td class="tabular">{{ row.totals.completed }}</td>
                  <td class="tabular">{{ rate(row.totals.attendanceRate) }}</td><td class="tabular">{{ row.totals.paidAmount | mxn }}</td>
                  <td class="tabular">{{ row.totals.pendingAmount | mxn }}</td></tr>
              }</tbody>
            </table></div>
          } @else { <cm-empty title="Sin actividad en el periodo" icon="lucideActivity" /> }
        </section>
      }
    </cm-load-state>
  `,
})
export class DashboardPage implements OnInit {
  private readonly api = inject(ClinicApi);
  protected readonly auth = inject(AuthService);
  protected readonly actions = inject(Actions);
  protected readonly report = new ViewData<DashboardSummary | null>(null);
  protected readonly doctors = new ViewData<DoctorDto[]>([]);
  protected readonly range = signal<Range>('week');
  protected readonly presets = presets;
  protected readonly rangeError = signal('');
  protected to = clinicDate();
  protected from = addDays(this.to, -6);
  protected doctorId = '';
  private applied: DateFilter = { from: this.from, to: this.to };

  ngOnInit() {
    if (this.auth.role() !== 'Doctor') void this.doctors.load(() => allPages(page => this.api.doctors(page)));
    void this.reload();
  }

  setRange(range: Range) {
    this.range.set(range);
    this.rangeError.set('');
    if (range === 'custom') {
      this.from = this.applied.from;
      this.to = this.applied.to;
      return;
    }
    const to = clinicDate();
    const from = range === 'today' ? to : range === 'week' ? addDays(to, -6) : `${to.slice(0, 7)}-01`;
    this.applied = { from, to, doctorId: this.doctorId };
    void this.actions.run(`range:${range}`, () => this.reload());
  }

  setDoctor(id: string) {
    this.doctorId = id;
    this.applied = { ...this.applied, doctorId: id };
    void this.reload();
  }

  applyCustom() {
    const days = dayCount(this.from, this.to);
    if (!Number.isFinite(days) || days < 1 || days > 366 || this.from < '1900-01-01' || this.to > '9998-12-31') {
      this.rangeError.set('Elige fechas válidas, en orden y con un máximo de 366 días.');
      return;
    }
    this.rangeError.set('');
    this.applied = { from: this.from, to: this.to, doctorId: this.doctorId };
    void this.actions.run('custom', () => this.reload());
  }

  refresh() { void this.actions.run('refresh', () => this.reload()); }
  rate(rate: number | null) { return rate === null ? '—' : `${percentages.format(rate)} %`; }

  private reload() {
    const filter = this.applied;
    return this.report.load(() => value(this.api.dashboard(filter)), true);
  }
}
