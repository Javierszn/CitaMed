import { Component, ElementRef, HostListener, OnDestroy, OnInit, computed, effect, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { canCashier } from '../../core/access';
import { AuthService } from '../../core/auth.service';
import { allPages, ClinicApi } from '../../core/clinic-api';
import { AppointmentAction, WaitingRoomEntry } from '../../core/contracts';
import { WaitingRoomService } from '../../core/waiting-room.service';
import { ClinicDatePipe, ClockTimePipe, clinicDate } from '../../shared/dates';
import { initials } from '../../shared/presentation';
import { Actions, ViewData, value } from '../../shared/state';
import { ToastService } from '../../shared/toast.service';
import { WhatsAppButton } from '../../shared/whatsapp-button';
import { ActionButton, EmptyState, KpiCard, LoadState, Modal, StatusBadge } from '../../shared/ui';

@Component({
  imports: [FormsModule, RouterLink, ClinicDatePipe, ClockTimePipe, ActionButton, EmptyState, KpiCard, LoadState, Modal, StatusBadge, WhatsAppButton],
  providers: [Actions, WaitingRoomService],
  template: `
    <section #screen class="room-screen" [class.tv-mode]="tv()">
      @if (tv()) {
        <div class="tv-head"><div><h1>Sala de espera</h1><p>{{ date() | clinicDate:'long' }}</p></div>
        <cm-action icon="lucideX" (pressed)="toggleTv()">Salir de pantalla TV</cm-action></div>
        <div class="tv-list">
          @for (entry of displayEntries(); track entry.appointmentId) {
            <article class="tv-row"><strong class="tv-turn">{{ entry.turn }}</strong><div><strong>{{ entry.patient }}</strong><span>{{ entry.doctor }}</span></div><cm-status [status]="entry.status" /></article>
          } @empty { <cm-empty title="No hay pacientes en espera o en consulta" icon="lucideActivity" /> }
        </div>
      } @else {
        <div class="page-heading">
          <div><h1>Sala de espera</h1><p>Sigue las llegadas y el avance de las consultas de hoy.</p></div>
          <div class="heading-actions"><cm-action icon="lucideMonitor" (pressed)="toggleTv()">Vista pantalla TV</cm-action></div>
        </div>
        <div class="kpi-grid">
          <cm-kpi label="Citas de hoy" [amount]="entries().length" icon="lucideCalendarDays" />
          <cm-kpi label="En espera" [amount]="counts().waiting" icon="lucideClock3" tone="amber" />
          <cm-kpi label="En consulta" [amount]="counts().consulting" icon="lucideStethoscope" tone="blue" />
          <cm-kpi label="Completadas" [amount]="counts().done" icon="lucideCircleCheck" tone="green" />
        </div>
        <section class="panel">
          <header class="panel-head">
            <div><h2>Turnos de hoy</h2><p>{{ date() | clinicDate:'long' }}</p></div>
            <div class="heading-actions">
              <span class="live-chip" [attr.data-state]="room.status()" role="status"><i></i>{{ room.status() }}</span>
              <cm-action icon="lucideRefreshCw" [busy]="room.loading()" (pressed)="refresh()">Actualizar</cm-action>
            </div>
          </header>
          <cm-load-state [loading]="room.loading() && !room.snapshot()">
            @if (entries().length) {
              <div class="table-wrap"><table class="data-table waiting-table">
                <thead><tr><th scope="col">Turno</th><th scope="col">Paciente</th><th scope="col">Doctor</th><th scope="col">Hora</th><th scope="col">Estado</th><th scope="col">Acciones</th></tr></thead>
                <tbody>
                  @for (entry of entries(); track entry.appointmentId) {
                    <tr>
                      <td><strong class="turn-tag">{{ entry.turn }}</strong></td>
                      <td><span class="person"><span class="avatar">{{ initials(entry.patient) }}</span><strong>{{ entry.patient }}</strong></span></td>
                      <td>{{ entry.doctor }}</td><td class="tabular">{{ entry.startTime | clockTime }}</td><td><cm-status [status]="entry.status" /></td>
                      <td><div class="row-actions">
                        @if ((desk() || owned.data().has(entry.appointmentId)) && (entry.status === 'Scheduled' || entry.status === 'Confirmed' || entry.status === 'WaitingRoom')) {
                          <cm-whatsapp [appointmentId]="entry.appointmentId" />
                        }
                        @if (desk()) {
                          @if (entry.status === 'Scheduled') {
                            <cm-action variant="quiet" [busy]="busy(entry, 'confirm')" [disabled]="otherBusy(entry, 'confirm')" (pressed)="transition(entry, 'confirm')">Confirmar</cm-action>
                          }
                          @if (entry.status === 'Scheduled' || entry.status === 'Confirmed') {
                            <cm-action variant="primary" [busy]="busy(entry, 'check-in')" [disabled]="otherBusy(entry, 'check-in')" (pressed)="transition(entry, 'check-in')">Check-in</cm-action>
                            <cm-action variant="quiet" [busy]="busy(entry, 'no-show')" [disabled]="otherBusy(entry, 'no-show')" (pressed)="transition(entry, 'no-show')">No asistió</cm-action>
                          }
                          @if (entry.status === 'Scheduled' || entry.status === 'Confirmed' || entry.status === 'WaitingRoom') {
                            <cm-action variant="quiet" [busy]="busy(entry, 'cancel')" [disabled]="otherBusy(entry, 'cancel')" (pressed)="openCancel(entry)">Cancelar</cm-action>
                          }
                        }
                        @if (auth.role() === 'Doctor' && owned.data().has(entry.appointmentId)) {
                          @if (entry.status === 'WaitingRoom') {
                            <cm-action variant="primary" [busy]="busy(entry, 'start-consultation')" [disabled]="otherBusy(entry, 'start-consultation')" (pressed)="transition(entry, 'start-consultation')">Llamar a consulta</cm-action>
                          }
                          @if (entry.status === 'InConsultation' || entry.status === 'Completed') {
                            <a class="btn secondary" [routerLink]="['/consultations', entry.appointmentId]">Abrir consulta</a>
                          }
                          @if (entry.status === 'InConsultation') {
                            <cm-action variant="primary" [busy]="busy(entry, 'complete')" [disabled]="otherBusy(entry, 'complete')" (pressed)="transition(entry, 'complete')">Finalizar</cm-action>
                          }
                        }
                      </div></td>
                    </tr>
                  }
                </tbody>
              </table></div>
            } @else {
              <cm-empty [title]="room.snapshot() ? 'Sin citas para hoy' : 'Sala de espera no disponible'" [detail]="room.snapshot() ? 'Las citas de hoy aparecerán aquí.' : 'Usa Actualizar para volver a intentar.'" icon="lucideCalendarClock" />
            }
          </cm-load-state>
        </section>
      }
    </section>
    @if (cancelEntry(); as entry) {
      <cm-modal title="Cancelar cita" [detail]="entry.patient" [locked]="busy(entry, 'cancel')" (closed)="cancelEntry.set(null)">
        <form class="form-stack" (ngSubmit)="transition(entry, 'cancel')">
          <label>Motivo de cancelación<textarea name="reason" [(ngModel)]="reason" rows="3" required maxlength="500"></textarea></label>
          <div class="modal-actions">
            <cm-action [disabled]="busy(entry, 'cancel')" (pressed)="cancelEntry.set(null)">Volver</cm-action>
            <cm-action type="submit" variant="danger" [disabled]="!reason.trim()" [busy]="busy(entry, 'cancel')">Cancelar cita</cm-action>
          </div>
        </form>
      </cm-modal>
    }
  `,
})
export class WaitingRoomPage implements OnInit, OnDestroy {
  protected readonly auth = inject(AuthService);
  protected readonly room = inject(WaitingRoomService);
  private readonly api = inject(ClinicApi);
  private readonly toasts = inject(ToastService);
  private readonly actions = inject(Actions);
  private readonly screen = viewChild.required<ElementRef<HTMLElement>>('screen');
  protected readonly owned = new ViewData<Set<string>>(new Set());
  protected readonly initialDate = clinicDate();
  protected readonly date = computed(() => this.room.snapshot()?.date ?? this.initialDate);
  protected readonly entries = computed(() => [...(this.room.snapshot()?.entries ?? [])]
    .sort((a, b) => a.startTime.localeCompare(b.startTime) || a.turn - b.turn));
  protected readonly displayEntries = computed(() => this.entries().filter(row => row.status === 'WaitingRoom' || row.status === 'InConsultation'));
  protected readonly counts = computed(() => ({
    waiting: this.entries().filter(row => row.status === 'WaitingRoom').length,
    consulting: this.entries().filter(row => row.status === 'InConsultation').length,
    done: this.entries().filter(row => row.status === 'Completed').length,
  }));
  protected readonly desk = computed(() => canCashier(this.auth.role()));
  protected readonly tv = signal(false);
  protected readonly cancelEntry = signal<WaitingRoomEntry | null>(null);
  protected reason = '';
  protected readonly initials = initials;

  constructor() {
    effect(() => {
      const snapshot = this.room.snapshot();
      if (snapshot && this.auth.role() === 'Doctor') {
        const filter = { from: snapshot.date, to: snapshot.date };
        void this.owned.load(async () => new Set((await allPages(page => this.api.appointments(filter, page))).map(row => row.id)));
      }
    });
  }

  ngOnInit() { this.refresh(); }
  ngOnDestroy() {
    if (this.tv() && document.fullscreenElement === this.screen().nativeElement) void document.exitFullscreen?.().catch(() => {});
    this.room.stop();
    this.owned.reset();
  }

  refresh() {
    void this.room.reload();
    if (this.room.status() === 'Sin conexión') void this.room.start();
  }

  toggleTv() {
    if (this.tv()) {
      this.tv.set(false);
      if (document.fullscreenElement === this.screen().nativeElement) void document.exitFullscreen?.().catch(() => {});
    } else {
      this.tv.set(true);
      void this.screen().nativeElement.requestFullscreen?.().catch(() => {});
    }
  }

  @HostListener('document:fullscreenchange')
  onFullscreenChange() { if (!document.fullscreenElement) this.tv.set(false); }

  @HostListener('document:keydown.escape')
  onEscape() { if (this.tv()) this.toggleTv(); }

  openCancel(entry: WaitingRoomEntry) { this.reason = ''; this.cancelEntry.set(entry); }
  busy(entry: WaitingRoomEntry, action: AppointmentAction) { return this.actions.busy(this.key(entry, action)); }
  otherBusy(entry: WaitingRoomEntry, action: AppointmentAction) {
    return !this.busy(entry, action) && this.actions.any(`room:${entry.appointmentId}:`);
  }

  transition(entry: WaitingRoomEntry, action: AppointmentAction) {
    if (action === 'cancel' && !this.reason.trim()) return;
    void this.actions.run(this.key(entry, action), async () => {
      await value(this.api.transition(entry.appointmentId, action, action === 'cancel' ? { reason: this.reason.trim() } : null));
      if (action === 'cancel') this.cancelEntry.set(null);
      this.toasts.success('Estado de la cita actualizado.');
      await this.room.reload();
    });
  }

  private key(entry: WaitingRoomEntry, action: AppointmentAction) { return `room:${entry.appointmentId}:${action}`; }
}
