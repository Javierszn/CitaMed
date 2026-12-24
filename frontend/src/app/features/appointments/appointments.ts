import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { AuthService } from '../../core/auth.service';
import { allPages, ClinicApi } from '../../core/clinic-api';
import { AppointmentDto, DoctorDto, PatientDto } from '../../core/contracts';
import { ClinicDatePipe, ClockTimePipe, addDays, clinicDate } from '../../shared/dates';
import { WhatsAppButton } from '../../shared/whatsapp-button';
import { ViewData, value } from '../../shared/state';
import { ActionButton, EmptyState, LoadState, Paginator, StatusBadge } from '../../shared/ui';
import { BookingDialog } from './booking-dialog';

@Component({
  imports: [FormsModule, RouterLink, ClinicDatePipe, ClockTimePipe, ActionButton, EmptyState, LoadState, Paginator, StatusBadge, BookingDialog, WhatsAppButton],
  template: `
    <div class="page-heading"><div><h1>Agenda</h1><p>Consulta las citas y encuentra un horario disponible.</p></div>
      <cm-action variant="primary" icon="lucidePlus" [disabled]="!activeDoctors().length || patients.loading()" (pressed)="openBooking()">Nueva cita</cm-action></div>
    <section class="panel">
      <div class="panel-head filter-head">
        <div><h2>Citas</h2><p>{{ date() | clinicDate:'long' }}</p></div>
        <div class="filters">
          <cm-action icon="lucideChevronLeft" (pressed)="shift(-1)">Anterior</cm-action>
          <label class="compact-label">Fecha <input type="date" [ngModel]="date()" (ngModelChange)="setDate($event)" aria-label="Fecha de agenda"></label>
          <cm-action icon="lucideChevronRight" (pressed)="shift(1)">Siguiente</cm-action>
          <label class="compact-label">Doctor
            <select [ngModel]="doctorId()" (ngModelChange)="setDoctor($event)" [disabled]="auth.role() === 'Doctor'" aria-label="Filtrar por doctor">
              <option value="">{{ auth.role() === 'Doctor' ? 'Mi agenda' : 'Todos los doctores' }}</option>
              @for (doctor of visibleDoctors(); track doctor.id) { <option [value]="doctor.id">{{ doctor.fullName }}</option> }
            </select>
          </label>
          <cm-action icon="lucideRefreshCw" [busy]="list.loading()" (pressed)="reload()">Actualizar</cm-action>
        </div>
      </div>
      <cm-load-state [loading]="list.loading()" [failed]="list.failed()">
        @if (list.data().length) {
          <div class="table-wrap"><table class="data-table">
            <thead><tr><th scope="col">Horario</th><th scope="col">Paciente</th><th scope="col">Doctor</th><th scope="col">Estado</th><th scope="col">Acciones</th></tr></thead>
            <tbody>
              @for (row of list.data(); track row.id) {
                <tr>
                  <td class="tabular"><strong>{{ row.startTime | clockTime }}</strong> – {{ row.endTime | clockTime }}</td>
                  <td><strong>{{ patientNames().get(row.patientId)?.fullName || 'Paciente' }}</strong></td>
                  <td>{{ doctorNames().get(row.doctorId)?.fullName || 'Doctor' }}</td><td><cm-status [status]="row.status" /></td>
                  <td><div class="row-actions">
                    @if (reschedulable(row)) { <cm-action variant="quiet" (pressed)="openBooking(row)">Reprogramar</cm-action> }
                    @if (reschedulable(row) || row.status === 'WaitingRoom') { <cm-whatsapp [appointmentId]="row.id" /> }
                    @if (auth.role() === 'Doctor' && (row.status === 'InConsultation' || row.status === 'Completed')) {
                      <a class="btn secondary" [routerLink]="['/consultations', row.id]">Abrir consulta</a>
                    }
                  </div></td>
                </tr>
              }
            </tbody>
          </table></div>
        } @else { <cm-empty title="No hay citas con estos filtros" detail="Elige otra fecha o agenda una nueva cita." icon="lucideCalendarDays" /> }
      </cm-load-state>
      <cm-pagination [page]="page()" [count]="list.data().length" [busy]="list.loading()" (change)="goTo($event)" />
    </section>
    @if (booking()) {
      <cm-booking [doctors]="bookingDoctors()" [patients]="patients.data()" [initialDoctor]="doctorId()" [initialDate]="date()"
        [appointment]="editing()" (closed)="booking.set(false)" (booked)="booked($event)" />
    }
  `,
})
export class AppointmentsPage implements OnInit {
  private readonly api = inject(ClinicApi);
  protected readonly auth = inject(AuthService);
  protected readonly doctors = new ViewData<DoctorDto[]>([]);
  protected readonly patients = new ViewData<PatientDto[]>([]);
  protected readonly list = new ViewData<AppointmentDto[]>([]);
  protected readonly date = signal(clinicDate());
  protected readonly doctorId = signal('');
  protected readonly page = signal(1);
  protected readonly booking = signal(false);
  protected readonly editing = signal<AppointmentDto | null>(null);
  protected readonly doctorNames = computed(() => new Map(this.doctors.data().map(row => [row.id, row])));
  protected readonly patientNames = computed(() => new Map(this.patients.data().map(row => [row.id, row])));
  protected readonly visibleDoctors = computed(() => this.auth.role() === 'Doctor'
    ? this.doctors.data().filter(row => row.userId === this.auth.session()?.userId) : this.doctors.data());
  protected readonly activeDoctors = computed(() => this.visibleDoctors().filter(row => row.isActive));
  protected readonly bookingDoctors = computed(() => {
    const editedDoctor = this.editing()?.doctorId;
    return this.visibleDoctors().filter(row => row.isActive || row.id === editedDoctor);
  });

  ngOnInit() {
    void this.doctors.load(() => allPages(page => this.api.doctors(page)));
    void this.patients.load(() => allPages(page => this.api.patients('', page)));
    this.reload();
  }
  reload() {
    const date = this.date();
    const filter = { from: date, to: date, doctorId: this.auth.role() === 'Doctor' ? undefined : this.doctorId() };
    const page = this.page();
    void this.list.load(() => value(this.api.appointments(filter, page)), true);
  }
  setDate(date: string) { if (date) { this.date.set(date); this.goTo(1); } }
  shift(days: number) { this.setDate(addDays(this.date(), days)); }
  setDoctor(id: string) { this.doctorId.set(id); this.goTo(1); }
  goTo(page: number) { this.page.set(page); this.reload(); }
  openBooking(appointment: AppointmentDto | null = null) { this.editing.set(appointment); this.booking.set(true); }
  booked(appointment: AppointmentDto) { this.booking.set(false); this.setDate(appointment.appointmentDate); }
  reschedulable(row: AppointmentDto) { return row.status === 'Scheduled' || row.status === 'Confirmed'; }
}
