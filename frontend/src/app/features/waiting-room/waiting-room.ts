import { Component, ElementRef, HostListener, OnDestroy, OnInit, computed, effect, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { canCashier } from '../../core/access';
import { AuthService } from '../../core/auth.service';
import { allPages, ClinicApi } from '../../core/clinic-api';
import { AppointmentAction, AppointmentStatus, WaitingRoomEntry } from '../../core/contracts';
import { WaitingRoomService } from '../../core/waiting-room.service';
import { ClinicDatePipe, ClockTimePipe, clinicDate } from '../../shared/dates';
import { Actions, ViewData, value } from '../../shared/state';
import { ToastService } from '../../shared/toast.service';
import { WhatsAppButton } from '../../shared/whatsapp-button';
import { ActionButton, EmptyState, LoadState, Modal, StatusBadge } from '../../shared/ui';

const roomViews = [
  { id: 'all', label: 'Todos', empty: 'No hay citas para hoy' },
  { id: 'expected', label: 'Por llegar', empty: 'No hay pacientes por llegar' },
  { id: 'waiting', label: 'En espera', empty: 'No hay pacientes en espera' },
  { id: 'consulting', label: 'En consulta', empty: 'No hay consultas en curso' },
  { id: 'closed', label: 'Cerrados', empty: 'Aún no hay turnos cerrados' },
] as const;
type RoomView = typeof roomViews[number]['id'];
const stageStatuses: Record<Exclude<RoomView, 'all'>, readonly AppointmentStatus[]> = {
  expected: ['Scheduled', 'Confirmed'], waiting: ['WaitingRoom'], consulting: ['InConsultation'],
  closed: ['Completed', 'Cancelled', 'NoShow'],
};

@Component({
  imports: [FormsModule, RouterLink, ClinicDatePipe, ClockTimePipe, ActionButton, EmptyState, LoadState, Modal, StatusBadge, WhatsAppButton],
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
          <div><h1>Sala de espera</h1><p>{{ date() | clinicDate:'long' }} · Hora de Ciudad de México</p></div>
          <div class="heading-actions">
            <span class="live-chip" [attr.data-state]="room.status()" role="status"><i></i>{{ room.status() }}</span>
            <cm-action icon="lucideRefreshCw" [busy]="actions.busy('refresh')" (pressed)="refresh()">Actualizar</cm-action>
            <cm-action icon="lucideMonitor" (pressed)="toggleTv()">Vista pantalla TV</cm-action>
          </div>
        </div>
        @if (room.refreshFailed() && room.snapshot()) {
          <p class="notice room-stale" role="status">Falló la actualización. Estos turnos corresponden a la última carga.</p>
        }
        <section class="panel room-ledger" aria-label="Turnos de hoy">
          <div class="room-views" role="group" aria-label="Filtrar turnos por etapa">
            @for (option of filters(); track option.id) {
              <button type="button" [class.active]="view() === option.id" [attr.aria-pressed]="view() === option.id"
                [attr.data-stage]="option.id" (click)="view.set(option.id)">
                <span>{{ option.label }}</span><strong class="tabular">{{ room.snapshot() ? option.count : '—' }}</strong>
              </button>
            }
          </div>
          <cm-load-state [loading]="room.loading() && !room.snapshot()">
            @if (visibleEntries().length) {
              <div class="table-wrap"><table class="data-table waiting-table">
                <thead><tr><th scope="col">Hora y turno</th><th scope="col">Paciente y médico</th><th scope="col">Estado</th><th scope="col">Acciones</th></tr></thead>
                <tbody>
                  @for (entry of visibleEntries(); track entry.appointmentId) {
                    <tr [attr.data-status]="entry.status">
                      <th class="room-time" scope="row"><time class="tabular" [attr.datetime]="entry.startTime">{{ entry.startTime | clockTime }}</time><small>Turno {{ entry.turn }}</small></th>
                      <td class="room-person"><strong>{{ entry.patient }}</strong><span>{{ entry.doctor }}</span></td>
                      <td class="room-state"><cm-status [status]="entry.status" /></td>
                      <td><div class="row-actions">
                        @if (desk()) {
                          @if (entry.status === 'Scheduled' || entry.status === 'Confirmed') {
                            <cm-action variant="primary" [busy]="busy(entry, 'check-in')" [disabled]="otherBusy(entry, 'check-in')" (pressed)="transition(entry, 'check-in')">Registrar llegada</cm-action>
                          }
                          @if (entry.status === 'Scheduled') {
                            <cm-action variant="quiet" [busy]="busy(entry, 'confirm')" [disabled]="otherBusy(entry, 'confirm')" (pressed)="transition(entry, 'confirm')">Confirmar</cm-action>
                          }
                          @if (entry.status === 'Scheduled' || entry.status === 'Confirmed') {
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
                        @if ((desk() || owned.data().has(entry.appointmentId)) && (entry.status === 'Scheduled' || entry.status === 'Confirmed' || entry.status === 'WaitingRoom')) {
                          <cm-whatsapp [appointmentId]="entry.appointmentId" />
                        }
                      </div></td>
                    </tr>
                  }
                </tbody>
              </table></div>
            } @else {
              <cm-empty [title]="room.snapshot() ? emptyTitle() : 'Sala de espera no disponible'"
                [detail]="room.snapshot() ? '' : 'Pulsa Actualizar para volver a intentar.'" icon="lucideCalendarClock" />
              @if (room.snapshot()) {
                <div class="room-empty-action">
                  @if (!entries().length) {
                    <a class="btn secondary" routerLink="/appointments">Ir a la agenda</a>
                  } @else {
                    <cm-action (pressed)="view.set('all')">Ver todos los turnos</cm-action>
                  }
                </div>
              }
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
  protected readonly actions = inject(Actions);
  private readonly screen = viewChild.required<ElementRef<HTMLElement>>('screen');
  protected readonly owned = new ViewData<Set<string>>(new Set());
  protected readonly initialDate = clinicDate();
  protected readonly date = computed(() => this.room.snapshot()?.date ?? this.initialDate);
  protected readonly entries = computed(() => [...(this.room.snapshot()?.entries ?? [])]
    .sort((a, b) => a.startTime.localeCompare(b.startTime) || a.turn - b.turn));
  protected readonly displayEntries = computed(() => this.entries().filter(row => row.status === 'WaitingRoom' || row.status === 'InConsultation'));
  protected readonly view = signal<RoomView>('all');
  protected readonly filters = computed(() => roomViews.map(option => ({ ...option, count: this.forView(option.id).length })));
  protected readonly visibleEntries = computed(() => this.forView(this.view()));
  protected readonly emptyTitle = computed(() => roomViews.find(option => option.id === this.view())!.empty);
  protected readonly desk = computed(() => canCashier(this.auth.role()));
  protected readonly tv = signal(false);
  protected readonly cancelEntry = signal<WaitingRoomEntry | null>(null);
  protected reason = '';

  constructor() {
    effect(() => {
      const snapshot = this.room.snapshot();
      if (snapshot && this.auth.role() === 'Doctor') {
        const filter = { from: snapshot.date, to: snapshot.date };
        void this.owned.load(async () => new Set((await allPages(page => this.api.appointments(filter, page))).map(row => row.id)));
      }
    });
  }

  ngOnInit() {
    void this.room.reload();
    void this.room.start();
  }
  ngOnDestroy() {
    if (this.tv() && document.fullscreenElement === this.screen().nativeElement) void document.exitFullscreen?.().catch(() => {});
    this.room.stop();
    this.owned.reset();
  }

  refresh() {
    void this.actions.run('refresh', async () => {
      await this.room.reload();
      if (this.room.status() === 'Sin conexión') await this.room.start();
    });
  }

  private forView(view: RoomView) {
    const rows = this.entries();
    return view === 'all' ? rows : rows.filter(row => stageStatuses[view].includes(row.status));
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
