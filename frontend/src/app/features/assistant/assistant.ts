import { Component, ElementRef, computed, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { NgIcon } from '@ng-icons/core';
import { AuthService } from '../../core/auth.service';
import { allPages, ClinicApi } from '../../core/clinic-api';
import { AssistantResponse, AppointmentDto, DoctorDto } from '../../core/contracts';
import { clinicDate, ClockTimePipe } from '../../shared/dates';
import { Actions, ViewData, value } from '../../shared/state';
import { ActionButton } from '../../shared/ui';

const questions = ['Citas de hoy', 'Huecos disponibles', 'Pacientes en espera', 'Caja de hoy', 'Caja del mes', 'Redactar recordatorio'];
interface Exchange { id: number; question: string; response?: AssistantResponse; }

@Component({
  selector: 'cm-assistant',
  imports: [FormsModule, NgIcon, ClockTimePipe, ActionButton],
  providers: [Actions],
  template: `
    <dialog #drawer id="assistant-drawer" class="assistant-drawer" aria-labelledby="assistant-title" inert (close)="restoreFocus()">
        <header class="assistant-head">
          <div><h2 id="assistant-title">Copiloto</h2><p>Citas, sala de espera y caja.</p></div>
          <button class="icon-button" type="button" aria-label="Cerrar copiloto" (click)="close()"><ng-icon name="lucideX" /></button>
        </header>
        <section class="assistant-body">
          <div class="assistant-chips" aria-label="Consultas rápidas">
            @for (item of questions; track item) {
              <cm-action [busy]="pending() === item" [disabled]="actions.busy('ask')" (pressed)="ask(item, item)">{{ item }}</cm-action>
            }
          </div>
          <details class="assistant-filters">
            <summary>Elegir doctor, fecha o cita</summary>
            <div class="form-grid">
              @if (auth.role() !== 'Doctor') {
                <label>Doctor <select [(ngModel)]="doctorId" (ngModelChange)="loadAppointments()">
                  <option value="">Todos los doctores</option>
                  @for (doctor of doctors.data(); track doctor.id) { <option [value]="doctor.id">{{ doctor.fullName }}</option> }
                </select></label>
              }
              <label>Fecha <input type="date" [(ngModel)]="date" (ngModelChange)="loadAppointments()"></label>
              <label class="full-width">Cita para recordatorio
                <select [(ngModel)]="appointmentId" [disabled]="appointments.loading()">
                  <option value="">Redactar plantilla general</option>
                  @for (appointment of appointments.data(); track appointment.id) {
                    <option [value]="appointment.id">{{ appointment.startTime | clockTime }} · {{ doctorNames().get(appointment.doctorId) || 'Consulta' }}</option>
                  }
                </select>
              </label>
            </div>
          </details>
          <div class="assistant-thread" aria-live="polite" [attr.aria-busy]="actions.busy('ask')">
            @for (item of messages(); track item.id) {
              <article><p class="assistant-question">{{ item.question }}</p>
                @if (item.response; as response) {
                  <div class="assistant-answer">
                    <p>{{ response.answer }}</p>
                    <div class="assistant-answer-tools"><small>{{ response.source }}</small>
                      <cm-action variant="quiet" [busy]="actions.busy('copy:' + item.id)" (pressed)="copy(item.id, response.answer)">Copiar respuesta</cm-action>
                    </div>
                    @if (copyFeedback()?.id === item.id) { <p class="muted" role="status">{{ copyFeedback()?.message }}</p> }
                  </div>
                } @else { <p class="notice error">El copiloto no respondió. Intenta enviar la consulta de nuevo.</p> }
              </article>
            }
          </div>
        </section>
        <form class="assistant-form" (ngSubmit)="ask(question)">
          <label class="sr-only" for="assistant-question">Escribe tu consulta operativa</label>
          <input id="assistant-question" name="question" [(ngModel)]="question" maxlength="400" placeholder="¿Cuánto se cobró hoy?" required>
          <cm-action type="submit" variant="primary" [busy]="pending() === 'form'" [disabled]="!question.trim() || actions.busy('ask')">Enviar</cm-action>
        </form>
    </dialog>
    <div class="assistant-launcher">
      <button #launcher class="btn secondary" type="button" aria-haspopup="dialog" aria-controls="assistant-drawer" (click)="open()">
        <ng-icon name="lucideMessageCircle" aria-hidden="true" /> Copiloto
      </button>
    </div>
  `,
})
export class AssistantDrawer {
  private readonly api = inject(ClinicApi);
  private readonly drawer = viewChild.required<ElementRef<HTMLDialogElement>>('drawer');
  private readonly launcher = viewChild.required<ElementRef<HTMLButtonElement>>('launcher');
  protected readonly auth = inject(AuthService);
  protected readonly actions = inject(Actions);
  protected readonly pending = signal('');
  protected readonly copyFeedback = signal<{ id: number; message: string } | null>(null);
  protected readonly messages = signal<Exchange[]>([]);
  protected readonly doctors = new ViewData<DoctorDto[]>([]);
  protected readonly appointments = new ViewData<AppointmentDto[]>([]);
  protected readonly doctorNames = computed(() => new Map(this.doctors.data().map(doctor => [doctor.id, doctor.fullName])));
  protected readonly questions = questions;
  protected question = '';
  protected doctorId = '';
  protected date = clinicDate();
  protected appointmentId = '';
  private nextId = 0;

  open() {
    const drawer = this.drawer().nativeElement;
    if (drawer.open) return;
    drawer.inert = false;
    drawer.showModal();
    if (!this.doctors.data().length && !this.doctors.loading()) {
      void this.doctors.load(() => allPages(page => this.api.doctors(page)));
    }
    this.loadAppointments();
  }

  close() {
    this.drawer().nativeElement.close();
    this.restoreFocus();
  }

  restoreFocus() {
    const drawer = this.drawer().nativeElement;
    if (drawer.open || drawer.inert) return;
    drawer.inert = true;
    this.launcher().nativeElement.focus({ preventScroll: true });
  }

  loadAppointments() {
    const { date, doctorId } = this;
    this.appointmentId = '';
    if (!date) { this.appointments.reset(); return; }
    void this.appointments.load(async () => {
      const rows = await value(this.api.appointments({ from: date, to: date, doctorId }));
      return rows.filter(row => row.status === 'Scheduled' || row.status === 'Confirmed' || row.status === 'WaitingRoom');
    }, true);
  }

  ask(input: string, trigger = 'form') {
    const question = input.trim();
    if (!question || this.actions.busy('ask')) return;
    this.question = '';
    void this.actions.run('ask', async () => {
      this.pending.set(trigger);
      const id = ++this.nextId;
      try {
        const response = await value(this.api.ask({ question, doctorId: this.doctorId || undefined,
          date: trigger === 'Citas de hoy' ? clinicDate() : this.date || undefined,
          appointmentId: this.appointmentId || undefined }));
        this.messages.update(items => [...items.slice(-9), { id, question, response }]);
      } catch {
        this.messages.update(items => [...items.slice(-9), { id, question }]);
      } finally {
        this.pending.set('');
      }
    });
  }

  copy(id: number, answer: string) {
    this.copyFeedback.set(null);
    void this.actions.run(`copy:${id}`, async () => {
      try {
        await navigator.clipboard.writeText(answer);
        this.copyFeedback.set({ id, message: 'Respuesta copiada.' });
      } catch {
        this.copyFeedback.set({ id, message: 'El navegador bloqueó la copia. Selecciona el texto para copiarlo.' });
      }
    });
  }
}
