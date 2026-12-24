import { HttpErrorResponse } from '@angular/common/http';
import { Component, OnInit, inject, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ClinicApi } from '../../core/clinic-api';
import { AppointmentDto, DoctorDto, PatientDto, SlotDto } from '../../core/contracts';
import { clinicDate, ClockTimePipe } from '../../shared/dates';
import { nullable } from '../../shared/presentation';
import { Actions, ViewData, value } from '../../shared/state';
import { ToastService } from '../../shared/toast.service';
import { ActionButton, Modal, SlotPicker } from '../../shared/ui';

@Component({
  selector: 'cm-booking', imports: [FormsModule, Modal, SlotPicker, ActionButton, ClockTimePipe],
  providers: [Actions],
  template: `<cm-modal [title]="appointment() ? 'Reprogramar cita' : 'Nueva cita'" [locked]="actions.busy('book')" (closed)="closed.emit()">
    <form class="form-stack" (ngSubmit)="save()">
      <div class="form-grid">
        <label>Doctor
          <select name="doctor" [(ngModel)]="doctorId" (ngModelChange)="loadSlots()" [disabled]="!!appointment() || actions.busy('book')" required>
            <option value="">Selecciona un doctor</option>
            @for (doctor of doctors(); track doctor.id) { <option [value]="doctor.id">{{ doctor.fullName }}</option> }
          </select>
        </label>
        <label>Fecha <input type="date" name="date" [(ngModel)]="date" (ngModelChange)="loadSlots()" [min]="portal() ? today : '1900-01-01'" [disabled]="actions.busy('book')" required></label>
      </div>
      @if (!portal() && !appointment()) {
        <label>Paciente
          <select name="patient" [(ngModel)]="patientId" [disabled]="actions.busy('book')" required>
            <option value="">Selecciona un paciente</option>
            @for (patient of patients(); track patient.id) { <option [value]="patient.id">{{ patient.fullName }}</option> }
          </select>
        </label>
        @if (!patients().length) { <p class="notice">No hay pacientes disponibles para esta cuenta.</p> }
      }
      @if (doctorId && date) {
        <fieldset [disabled]="actions.busy('book')">
          <legend>Horarios</legend>
          <cm-slots [slots]="slots.data()" [loading]="slots.loading()" [failed]="slots.failed()" [selected]="selected()?.startTime || ''" (choose)="selected.set($event)" />
        </fieldset>
      }
      @if (selected(); as slot) { <p class="muted">Horario seleccionado · {{ slot.startTime | clockTime }}–{{ slot.endTime | clockTime }}</p> }
      @if (!appointment()) {
        <label>Motivo de la cita <textarea name="reason" [(ngModel)]="reason" maxlength="500" rows="2" placeholder="Opcional"></textarea></label>
      }
      <div class="modal-actions">
        <cm-action [disabled]="actions.busy('book')" (pressed)="closed.emit()">Volver</cm-action>
        <cm-action type="submit" variant="primary" [busy]="actions.busy('book')" [disabled]="!selected() || (!portal() && !appointment() && !patientId)">
          {{ appointment() ? 'Guardar cambio' : 'Agendar cita' }}
        </cm-action>
      </div>
    </form>
  </cm-modal>`,
})
export class BookingDialog implements OnInit {
  readonly doctors = input.required<readonly DoctorDto[]>();
  readonly patients = input<readonly PatientDto[]>([]);
  readonly portal = input(false);
  readonly initialDate = input(clinicDate());
  readonly initialDoctor = input('');
  readonly appointment = input<AppointmentDto | null>(null);
  readonly closed = output<void>();
  readonly booked = output<AppointmentDto>();
  private readonly api = inject(ClinicApi);
  private readonly toast = inject(ToastService);
  protected readonly actions = inject(Actions);
  protected readonly slots = new ViewData<SlotDto[]>([]);
  protected readonly selected = signal<SlotDto | null>(null);
  protected readonly today = clinicDate();
  protected doctorId = '';
  protected patientId = '';
  protected date = '';
  protected reason = '';

  ngOnInit() {
    const appointment = this.appointment();
    this.doctorId = appointment?.doctorId || this.initialDoctor() || this.doctors()[0]?.id || '';
    this.date = appointment?.appointmentDate || this.initialDate();
    this.loadSlots();
  }

  loadSlots() {
    this.selected.set(null);
    const { doctorId, date } = this;
    if (doctorId && date) void this.slots.load(() => value(this.api.slots(doctorId, date)), true);
    else this.slots.reset();
  }

  save() {
    const slot = this.selected();
    const appointment = this.appointment();
    if (!slot || !this.doctorId || !this.date || (!this.portal() && !appointment && !this.patientId)) return;
    void this.actions.run('book', async () => {
      const times = { appointmentDate: this.date, startTime: slot.startTime, endTime: slot.endTime };
      try {
        const booked = await value(appointment
          ? this.api.reschedule(appointment.id, times)
          : this.api.book({ ...times, doctorId: this.doctorId, patientId: this.portal() ? null : this.patientId, reason: nullable(this.reason) }));
        this.toast.success(appointment ? 'Cita reprogramada.' : 'Cita agendada.');
        this.booked.emit(booked);
      } catch (error) {
        if (error instanceof HttpErrorResponse && error.status === 409) this.loadSlots();
        throw error;
      }
    });
  }
}
