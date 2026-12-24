import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { NgIcon } from '@ng-icons/core';
import { allPages, ClinicApi } from '../../core/clinic-api';
import { AuditDto, UserDto } from '../../core/contracts';
import { ClinicDatePipe } from '../../shared/dates';
import { ViewData, value } from '../../shared/state';
import { ActionButton, EmptyState, LoadState, Paginator, StatusBadge } from '../../shared/ui';

const names: Readonly<Record<string, string>> = {
  Appointment: 'Cita', ConsultationRecord: 'Consulta', PaymentCharge: 'Cargo',
  Added: 'Creación', Modified: 'Actualización', Deleted: 'Eliminación',
  AppointmentDate: 'Fecha de la cita', DoctorId: 'Doctor', PatientId: 'Paciente', Status: 'Estado',
  StartTime: 'Hora de inicio', EndTime: 'Hora de fin', Reason: 'Motivo', CheckedInAt: 'Llegada',
  StartedAt: 'Inicio de consulta', CompletedAt: 'Fin de consulta', CancellationReason: 'Motivo de cancelación',
  ClinicalNotes: 'Notas clínicas', Diagnosis: 'Diagnóstico', ChiefComplaint: 'Motivo clínico', PrescriptionItem: 'Receta',
  WeightKg: 'Peso', HeightCm: 'Talla', BloodPressure: 'Presión arterial', TemperatureC: 'Temperatura',
  CreatedAt: 'Fecha de creación', UpdatedAt: 'Fecha de actualización', AppointmentId: 'Cita',
  Amount: 'Importe', Concept: 'Concepto', Method: 'Método', PaidAt: 'Fecha de pago', Reference: 'Referencia', RecordedByUserId: 'Usuario de caja',
};

@Component({
  imports: [NgIcon, ClinicDatePipe, ActionButton, EmptyState, LoadState, Paginator, StatusBadge],
  template: `
    <div class="page-heading"><div><h1>Auditoría</h1><p>Historial de cambios en citas, consultas y cargos.</p></div>
      <cm-action icon="lucideRefreshCw" [busy]="audit.loading()" (pressed)="goTo(page())">Actualizar</cm-action></div>
    <section class="panel">
      <header class="panel-head"><div><h2>Registro de actividad</h2><p>Actor, campos modificados y transiciones registradas.</p></div></header>
      <cm-load-state [loading]="audit.loading()" [failed]="audit.failed()">
        @if (audit.data().length) {
          <div class="table-wrap"><table class="data-table audit-table">
            <thead><tr><th scope="col">Fecha</th><th scope="col">Actor</th><th scope="col">Operación</th><th scope="col">Cambios</th></tr></thead>
            <tbody>@for (row of audit.data(); track row.id) {
              <tr><td>{{ row.occurredAt | clinicDate:'datetime' }}</td>
                <td>{{ row.userId ? (usersById().get(row.userId) || row.userId) : 'Sistema' }}</td>
                <td><strong>{{ label(row.entityType) }} · {{ label(row.operation) }}</strong><small class="cell-note">{{ row.entityId }}</small></td>
                <td>
                  @if (row.previousStatus || row.currentStatus) {
                    <div class="status-diff">
                      @if (row.previousStatus) { <cm-status [status]="row.previousStatus" /> } @else { <span>—</span> }
                      <ng-icon name="lucideArrowRight" aria-label="cambió a" />
                      @if (row.currentStatus) { <cm-status [status]="row.currentStatus" /> } @else { <span>—</span> }
                    </div>
                  }
                  <div class="field-chips">@for (field of fields(row); track field) { <span>{{ label(field) }}</span> }</div>
                </td>
              </tr>
            }</tbody>
          </table></div>
        } @else { <cm-empty title="No hay eventos en esta página" icon="lucideClipboardList" /> }
      </cm-load-state>
      <cm-pagination [page]="page()" [count]="audit.data().length" [busy]="audit.loading()" (change)="goTo($event)" />
    </section>
  `,
})
export class AuditPage implements OnInit {
  private readonly api = inject(ClinicApi);
  protected readonly audit = new ViewData<AuditDto[]>([]);
  protected readonly users = new ViewData<UserDto[]>([]);
  protected readonly usersById = computed(() => new Map(this.users.data().map(user => [user.id, user.fullName])));
  protected readonly page = signal(1);
  ngOnInit() { this.goTo(1); void this.users.load(() => allPages(page => this.api.users(page))); }
  goTo(page: number) { this.page.set(page); void this.audit.load(() => value(this.api.audit(page)), true); }
  label(key: string) { return names[key] ?? key; }
  fields(row: AuditDto) { return row.changedFields.split(',').filter(Boolean); }
}
