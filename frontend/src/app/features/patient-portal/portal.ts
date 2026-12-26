import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { NgIcon } from '@ng-icons/core';
import { allPages, ClinicApi } from '../../core/clinic-api';
import { AppointmentDto, ChargeDto, ClinicContactDto, DoctorDto } from '../../core/contracts';
import { ClinicDatePipe, ClockTimePipe, MxnPipe, addDays, clinicDate, clinicTime, dayCount } from '../../shared/dates';
import { Actions, ViewData, saveFile, value } from '../../shared/state';
import { ToastService } from '../../shared/toast.service';
import { ActionButton, EmptyState, LoadState, Paginator, StatusBadge } from '../../shared/ui';
import { BookingDialog } from '../appointments/booking-dialog';

type Section = 'upcoming' | 'history' | 'receipts';
const sections: readonly { key: Section; label: string }[] = [
  { key: 'upcoming', label: 'Próximas citas' }, { key: 'history', label: 'Historial y recetas' }, { key: 'receipts', label: 'Recibos' },
];

@Component({
  imports: [FormsModule, NgIcon, ClinicDatePipe, ClockTimePipe, MxnPipe, ActionButton, EmptyState, LoadState, Paginator, StatusBadge, BookingDialog],
  providers: [Actions],
  template: `
    <div class="page-heading">
      <div><h1>Mi portal</h1><p>Consulta tus próximas visitas, recetas y recibos.</p></div>
      <div class="heading-actions portal-actions">
        <cm-action icon="lucidePlus" variant="primary" [disabled]="!doctors.data().length" (pressed)="booking.set(true)">Agendar cita</cm-action>
        @if (clinic.data()?.whatsAppUrl; as link) {
          <a class="btn secondary portal-quick-contact" [href]="link" target="_blank" rel="noopener noreferrer"><ng-icon name="lucideMessageCircle" /> Contactar a la clínica por WhatsApp</a>
        }
      </div>
    </div>
    <div class="portal-workspace">
    <section class="panel portal-visits" aria-label="Citas y documentos">
      <div class="panel-head"><div class="segmented" aria-label="Sección del portal">
        @for (item of sections; track item.key) {
          <button type="button" [class.active]="section() === item.key" [attr.aria-pressed]="section() === item.key" (click)="select(item.key)">{{ item.label }}</button>
        }
      </div></div>
      @if (section() !== 'receipts') {
        <details class="portal-period">
          <summary>Filtrar por fechas</summary>
          <form class="filters" (ngSubmit)="consult()">
            <label>Desde <input type="date" name="from" [(ngModel)]="from" required></label>
            <label>Hasta <input type="date" name="to" [(ngModel)]="to" required></label>
            <cm-action type="submit" icon="lucideSearch" [busy]="actions.busy('consult')">Consultar</cm-action>
          </form>
        </details>
        <cm-load-state [loading]="appointments.loading()" [failed]="appointments.failed()">
          <div class="stacked-list portal-list">
            @for (row of appointments.data(); track row.id; let first = $first) {
              <article class="visit-entry" [class.next-visit]="first && section() === 'upcoming'">
                <div class="visit-clock">
                  <time class="tabular" [attr.datetime]="row.startTime">{{ row.startTime | clockTime }}–{{ row.endTime | clockTime }}</time>
                  <time [attr.datetime]="row.appointmentDate">{{ row.appointmentDate | clinicDate }}</time>
                </div>
                <div class="visit-details">
                  @if (first && section() === 'upcoming') { <small>Próxima visita del periodo</small> }
                  <strong>{{ doctorNames().get(row.doctorId) || 'Consulta médica' }}</strong>
                </div>
                <cm-status [status]="row.status" />
                @if (row.status === 'Completed' || row.status === 'InConsultation') {
                  <cm-action icon="lucideArrowDownToLine" [busy]="actions.busy('prescription:' + row.id)" (pressed)="prescription(row.id)">Receta PDF</cm-action>
                }
              </article>
            } @empty {
              <cm-empty [title]="section() === 'upcoming' ? 'No hay próximas citas en este periodo' : 'Sin citas en el historial de este periodo'"
                [detail]="section() === 'upcoming' ? 'Cambia las fechas o agenda tu próxima visita.' : 'Consulta un periodo anterior para encontrar tus visitas.'"
                icon="lucideCalendarClock" />
            }
          </div>
        </cm-load-state>
      } @else {
        <cm-load-state [loading]="charges.loading()" [failed]="charges.failed()">
          <div class="stacked-list portal-list">
            @for (row of charges.data(); track row.id) {
              <article><div><strong>{{ row.concept }} · {{ row.amount | mxn }}</strong><span class="muted">{{ row.paidAt | clinicDate:'datetime' }}</span></div>
                <cm-action icon="lucideArrowDownToLine" [busy]="actions.busy('receipt:' + row.id)" (pressed)="receipt(row.id)">Recibo PDF</cm-action></article>
            } @empty { <cm-empty title="No tienes recibos disponibles" icon="lucideWallet" /> }
          </div>
        </cm-load-state>
        <cm-pagination [page]="page()" [count]="charges.data().length" [busy]="charges.loading()" (change)="loadCharges($event)" />
      }
    </section>
    @if (clinic.data(); as contact) {
      <aside class="panel portal-contact">
        <h2>{{ contact.name }}</h2>
        <address>{{ contact.clinicAddress }}<span>{{ contact.phone }}</span></address>
        @if (contact.whatsAppUrl; as link) {
          <a class="btn secondary" [href]="link" target="_blank" rel="noopener noreferrer"><ng-icon name="lucideMessageCircle" /> Contactar a la clínica por WhatsApp</a>
        }
      </aside>
    }
    </div>
    @if (booking()) {
      <cm-booking [doctors]="doctors.data()" [portal]="true" (closed)="booking.set(false)" (booked)="booked($event)" />
    }
  `,
})
export class PortalPage implements OnInit {
  private readonly api = inject(ClinicApi);
  private readonly toast = inject(ToastService);
  protected readonly actions = inject(Actions);
  protected readonly sections = sections;
  protected readonly section = signal<Section>('upcoming');
  protected readonly appointments = new ViewData<AppointmentDto[]>([]);
  protected readonly charges = new ViewData<ChargeDto[]>([]);
  protected readonly doctors = new ViewData<DoctorDto[]>([]);
  protected readonly clinic = new ViewData<ClinicContactDto | null>(null);
  protected readonly doctorNames = computed(() => new Map(this.doctors.data().map(doctor => [doctor.id, doctor.fullName])));
  protected readonly booking = signal(false);
  protected readonly page = signal(1);
  protected from = clinicDate();
  protected to = addDays(this.from, 30);

  ngOnInit() {
    void this.doctors.load(() => allPages(page => this.api.doctors(page)));
    void this.clinic.load(() => value(this.api.contact()));
    this.loadAppointments();
  }

  select(section: Section) {
    if (this.section() === section) return;
    this.section.set(section);
    const today = clinicDate();
    if (section === 'receipts') this.loadCharges(1);
    else {
      this.from = section === 'history' ? addDays(today, -92) : today;
      this.to = section === 'history' ? today : addDays(today, 30);
      this.loadAppointments();
    }
  }

  consult() { void this.actions.run('consult', () => this.loadAppointments()); }

  async loadAppointments() {
    const filter = { from: this.from, to: this.to };
    const days = dayCount(filter.from, filter.to);
    if (!Number.isFinite(days) || days < 1 || days > 93) {
      this.toast.error('Elige un rango válido de hasta 93 días.');
      return;
    }
    const section = this.section();
    const today = clinicDate();
    const now = clinicTime();
    const upcoming = (row: AppointmentDto) => !['Completed', 'Cancelled', 'NoShow'].includes(row.status) &&
      (row.appointmentDate > today || (row.appointmentDate === today &&
        (row.endTime.slice(0, 5) > now || ['WaitingRoom', 'InConsultation'].includes(row.status))));
    await this.appointments.load(async () => {
      const appointments = await allPages(page => this.api.appointments(filter, page));
      return section === 'upcoming' ? appointments.filter(upcoming) : appointments.filter(row => !upcoming(row)).reverse();
    }, true);
  }

  loadCharges(page: number) {
    this.page.set(page);
    void this.charges.load(() => value(this.api.charges(undefined, page)), true);
  }

  booked(row: AppointmentDto) {
    this.booking.set(false);
    this.section.set('upcoming');
    this.from = clinicDate();
    this.to = addDays(this.from, 30);
    if (row.appointmentDate > this.to) { this.from = row.appointmentDate; this.to = addDays(this.from, 30); }
    this.loadAppointments();
  }

  prescription(id: string) { void this.actions.run(`prescription:${id}`, () => saveFile(this.api.prescription(id), `receta-${id}.pdf`)); }
  receipt(id: string) { void this.actions.run(`receipt:${id}`, () => saveFile(this.api.receipt(id), `recibo-${id}.pdf`)); }
}
