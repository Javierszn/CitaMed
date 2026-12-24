import { HttpErrorResponse } from '@angular/common/http';
import { Component, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormBuilder, FormControl, ReactiveFormsModule, Validators } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { NgIcon } from '@ng-icons/core';
import { ClinicApi } from '../../core/clinic-api';
import { AppointmentDto, ConsultationDto, MedicationOrder, PatientDto, SaveConsultationRequest } from '../../core/contracts';
import { ClinicDatePipe, ClockTimePipe } from '../../shared/dates';
import { nullable } from '../../shared/presentation';
import { Actions, ViewData, saveFile, value } from '../../shared/state';
import { ToastService } from '../../shared/toast.service';
import { ActionButton, EmptyState, LoadState, StatusBadge } from '../../shared/ui';

interface RecordView { appointment: AppointmentDto; patient: PatientDto; record: ConsultationDto | null; }
const emptyMedication: MedicationOrder = { medication: '', dosage: '', frequency: '', duration: '', instructions: null };

@Component({
  imports: [ReactiveFormsModule, RouterLink, NgIcon, ClinicDatePipe, ClockTimePipe, ActionButton, EmptyState, LoadState, StatusBadge],
  providers: [Actions],
  template: `
    <div class="page-heading"><div><a class="back-link" routerLink="/appointments"><ng-icon name="lucideArrowLeft" /> Agenda</a>
      <h1>Consulta médica</h1><p>Registra la atención y prepara la receta del paciente.</p></div>
      @if (record()?.prescription?.length) {
        <cm-action icon="lucideArrowDownToLine" [busy]="actions.busy('pdf')" (pressed)="download()">Descargar receta PDF</cm-action>
      }
    </div>
    <cm-load-state [loading]="view.loading()" [failed]="view.failed()">
      @if (view.data(); as item) {
        <div class="panel patient-strip">
          <div class="person"><span class="avatar large"><ng-icon name="lucideUsers" /></span>
            <div><strong>{{ item.patient.fullName }}</strong><p>{{ item.appointment.appointmentDate | clinicDate }} · {{ item.appointment.startTime | clockTime }}</p></div>
          </div>
          <cm-status [status]="item.appointment.status" />
          <div class="allergies"><strong>Alergias</strong><span>{{ item.patient.allergies || 'Sin registro' }}</span></div>
        </div>
        @if (item.appointment.status === 'InConsultation' || item.appointment.status === 'Completed') {
          <form [formGroup]="form" (ngSubmit)="save()" class="form-stack">
            <section class="panel section-pad"><h2>Signos vitales</h2>
              <div class="form-grid four" formGroupName="vitals">
                <label>Peso (kg)<input type="number" formControlName="weightKg" min="0.1" max="700" step="0.01" placeholder="kg"></label>
                <label>Talla (cm)<input type="number" formControlName="heightCm" min="10" max="300" step="0.01" placeholder="cm"></label>
                <label>Presión arterial<input formControlName="bloodPressure" maxlength="32" placeholder="120/80"></label>
                <label>Temperatura (°C)<input type="number" formControlName="temperatureC" min="20" max="50" step="0.01" placeholder="°C"></label>
              </div>
            </section>
            <section class="panel section-pad"><h2>Expediente clínico</h2>
              <div class="form-stack">
                <label>Motivo de consulta<textarea formControlName="chiefComplaint" rows="2" maxlength="1000" required></textarea></label>
                <label>Notas clínicas privadas<textarea formControlName="clinicalNotes" rows="5" maxlength="8000"></textarea></label>
                <label>Diagnóstico<textarea formControlName="diagnosis" rows="3" maxlength="2000" required></textarea></label>
              </div>
            </section>
            <section class="panel section-pad">
              <div class="section-heading"><h2>Receta médica</h2>
                <cm-action icon="lucidePlus" [disabled]="prescription.length >= 30" (pressed)="addMedication()">Agregar medicamento</cm-action>
              </div>
              <div class="form-stack" formArrayName="prescription">
                @for (medication of prescription.controls; track medication; let i = $index) {
                  <fieldset class="subpanel" [formGroupName]="i"><legend>Medicamento {{ i + 1 }}</legend>
                    <div class="form-grid">
                      <label>Medicamento <input formControlName="medication" maxlength="200" required></label>
                      <label>Dosis <input formControlName="dosage" maxlength="120" required></label>
                      <label>Frecuencia <input formControlName="frequency" maxlength="120" required></label>
                      <label>Duración <input formControlName="duration" maxlength="120" required></label>
                      <label class="full-width">Indicaciones <textarea formControlName="instructions" rows="2" maxlength="1000"></textarea></label>
                    </div>
                    <cm-action icon="lucideTrash2" variant="quiet" (pressed)="prescription.removeAt(i)">Quitar medicamento</cm-action>
                  </fieldset>
                } @empty { <p class="muted">Sin medicamentos en esta consulta.</p> }
              </div>
            </section>
            @if (form.invalid && submitted()) { <p class="notice error" role="alert">Completa los campos requeridos y revisa los rangos de los signos vitales.</p> }
            <div class="modal-actions">
              @if (record(); as saved) { <span class="muted">Actualizada {{ saved.updatedAt | clinicDate:'datetime' }}</span> }
              <cm-action type="submit" variant="primary" icon="lucideCheck" [busy]="actions.busy('save')">Guardar consulta</cm-action>
            </div>
          </form>
        } @else {
          <section class="panel"><cm-empty title="La consulta aún no está disponible" detail="Llama al paciente desde la sala de espera para comenzar." icon="lucideStethoscope" /></section>
        }
      }
    </cm-load-state>
  `,
})
export class ConsultationPage {
  private readonly api = inject(ClinicApi);
  private readonly route = inject(ActivatedRoute);
  private readonly fb = inject(FormBuilder);
  private readonly toast = inject(ToastService);
  protected readonly actions = inject(Actions);
  protected readonly view = new ViewData<RecordView | null>(null);
  protected readonly record = signal<ConsultationDto | null>(null);
  protected readonly submitted = signal(false);
  protected readonly prescription = this.fb.array<ReturnType<ConsultationPage['medicationForm']>>([]);
  protected readonly form = this.fb.nonNullable.group({
    vitals: this.fb.group({
      weightKg: new FormControl<number | null>(null, [Validators.min(0.1), Validators.max(700)]),
      heightCm: new FormControl<number | null>(null, [Validators.min(10), Validators.max(300)]),
      bloodPressure: this.fb.nonNullable.control('', Validators.maxLength(32)),
      temperatureC: new FormControl<number | null>(null, [Validators.min(20), Validators.max(50)]),
    }),
    chiefComplaint: ['', [Validators.required, Validators.maxLength(1000)]],
    clinicalNotes: ['', Validators.maxLength(8000)],
    diagnosis: ['', [Validators.required, Validators.maxLength(2000)]],
    prescription: this.prescription,
  });

  constructor() {
    this.route.paramMap.pipe(takeUntilDestroyed()).subscribe(params => {
      const id = params.get('appointmentId');
      if (!id) return;
      this.record.set(null);
      this.submitted.set(false);
      void this.view.load(async () => {
        const appointment = await value(this.api.appointment(id));
        const [patient, record] = await Promise.all([
          value(this.api.patient(appointment.patientId)),
          ['InConsultation', 'Completed'].includes(appointment.status) ? this.loadRecord(id) : Promise.resolve(null),
        ]);
        if (this.route.snapshot.paramMap.get('appointmentId') === id) this.fill(appointment, record);
        return { appointment, patient, record };
      }, true);
    });
  }

  addMedication() { if (this.prescription.length < 30) this.prescription.push(this.medicationForm(emptyMedication)); }

  save() {
    const appointment = this.view.data()?.appointment;
    if (!appointment) return;
    this.submitted.set(true);
    this.form.markAllAsTouched();
    if (this.form.invalid) return;
    void this.actions.run('save', async () => {
      const raw = this.form.getRawValue();
      const body: SaveConsultationRequest = {
        ...raw,
        vitals: { ...raw.vitals, bloodPressure: nullable(raw.vitals.bloodPressure) },
        prescription: raw.prescription.map(item => ({ ...item, instructions: nullable(item.instructions) })),
      };
      const saved = await value(this.api.saveConsultation(appointment.id, body));
      if (this.route.snapshot.paramMap.get('appointmentId') === appointment.id) this.record.set(saved);
      this.toast.success('Consulta guardada.');
    });
  }

  download() {
    const id = this.view.data()?.appointment.id;
    if (id) void this.actions.run('pdf', () => saveFile(this.api.prescription(id), `receta-${id}.pdf`));
  }

  private async loadRecord(id: string) {
    try { return await value(this.api.consultation(id)); }
    catch (error) {
      if (error instanceof HttpErrorResponse && error.status === 404) return null;
      throw error;
    }
  }

  private fill(appointment: AppointmentDto, record: ConsultationDto | null) {
    this.record.set(record);
    this.form.reset({
      chiefComplaint: record?.chiefComplaint ?? appointment.reason ?? '',
      clinicalNotes: record?.clinicalNotes ?? '',
      diagnosis: record?.diagnosis ?? '',
      vitals: { weightKg: record?.vitals.weightKg ?? null, heightCm: record?.vitals.heightCm ?? null,
        bloodPressure: record?.vitals.bloodPressure ?? '', temperatureC: record?.vitals.temperatureC ?? null },
    });
    this.prescription.clear();
    for (const item of record?.prescription ?? []) this.prescription.push(this.medicationForm(item));
  }

  private medicationForm(item: MedicationOrder) {
    return this.fb.nonNullable.group({
      medication: [item.medication, [Validators.required, Validators.maxLength(200)]],
      dosage: [item.dosage, [Validators.required, Validators.maxLength(120)]],
      frequency: [item.frequency, [Validators.required, Validators.maxLength(120)]],
      duration: [item.duration, [Validators.required, Validators.maxLength(120)]],
      instructions: [item.instructions ?? '', Validators.maxLength(1000)],
    });
  }
}
