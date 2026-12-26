import { HttpClient, HttpContext, HttpParams, HttpResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, firstValueFrom } from 'rxjs';
import {
  AppointmentAction, AppointmentDto, AssistantRequest, AssistantResponse, AuditDto, BookAppointmentRequest, CancelAppointmentRequest,
  CashSummary, ChargeDto, ConsultationDto, CreateChargeRequest, CreateDoctorRequest, CreateUserRequest,
  ClinicContactDto, DashboardSummary, DateFilter, DoctorDto, DoctorSettings, OrganizationDto, OrganizationRequest, PatientDto, PatientRequest,
  PayChargeRequest, ReplaceScheduleRequest, RescheduleAppointmentRequest, SaveConsultationRequest, ScheduleEntry,
  ProfileDto, ServiceDto, ServiceRequest, SessionDto, SlotDto, UserDto, WaitingRoomSnapshot, WhatsAppLinkDto,
} from './contracts';
import { MISSING_MESSAGE, QUIET_STATUSES } from './error.interceptor';

export const pageSize = 100;
type Param = string | number | undefined;
function params(values: Record<string, Param>): HttpParams {
  let query = new HttpParams();
  for (const [key, value] of Object.entries(values)) {
    if (value !== undefined && value !== '') query = query.set(key, value);
  }
  return query;
}

export async function allPages<T>(getPage: (page: number) => Observable<T[]>): Promise<T[]> {
  const results: T[] = [];
  for (let page = 1; page <= 10_000; page++) {
    const rows = await firstValueFrom(getPage(page));
    results.push(...rows);
    if (rows.length < pageSize) break;
  }
  return results;
}

@Injectable({ providedIn: 'root' })
export class ClinicApi {
  private readonly http = inject(HttpClient);

  session() { return this.http.get<SessionDto>('/api/auth/session'); }
  profile() { return this.http.get<ProfileDto>('/api/profile'); }
  updateProfile(fullName: string) { return this.http.put<ProfileDto>('/api/profile', { fullName }); }
  changePassword(currentPassword: string, newPassword: string) {
    return this.http.put<void>('/api/profile/password', { currentPassword, newPassword });
  }
  avatar() {
    return this.http.get('/api/profile/avatar', { responseType: 'blob', context: new HttpContext().set(QUIET_STATUSES, [404]) });
  }
  uploadAvatar(file: File) {
    const form = new FormData();
    form.append('file', file);
    return this.http.post<void>('/api/profile/avatar', form);
  }
  removeAvatar() { return this.http.delete<void>('/api/profile/avatar'); }
  contact() { return this.http.get<ClinicContactDto>('/api/clinic/contact'); }
  dashboard(filter: DateFilter) {
    return this.http.get<DashboardSummary>('/api/dashboard/summary', { params: params({ ...filter }) });
  }
  ask(request: AssistantRequest) { return this.http.post<AssistantResponse>('/api/assistant/ask', request); }

  waitingRoom() {
    return this.http.get<WaitingRoomSnapshot>('/api/waiting-room', {
      context: new HttpContext().set(QUIET_STATUSES, [0, 500, 502, 503, 504]),
    });
  }
  appointments(filter: DateFilter, page = 1) {
    return this.http.get<AppointmentDto[]>('/api/appointments', { params: params({ ...filter, page }) });
  }
  appointment(id: string) { return this.http.get<AppointmentDto>(`/api/appointments/${id}`); }
  appointmentWhatsApp(id: string) {
    return this.http.get<WhatsAppLinkDto>(`/api/appointments/${id}/whatsapp`);
  }
  slots(doctorId: string, date: string) {
    return this.http.get<SlotDto[]>('/api/appointments/slots', { params: params({ doctorId, date }) });
  }
  book(body: BookAppointmentRequest) { return this.http.post<AppointmentDto>('/api/appointments', body); }
  reschedule(id: string, body: RescheduleAppointmentRequest) {
    return this.http.put<AppointmentDto>(`/api/appointments/${id}/reschedule`, body);
  }
  transition(id: string, action: AppointmentAction, body: CancelAppointmentRequest | null = null) {
    return this.http.post<AppointmentDto>(`/api/appointments/${id}/${action}`, body);
  }

  consultation(id: string) {
    return this.http.get<ConsultationDto>(`/api/consultations/${id}`, {
      context: new HttpContext().set(QUIET_STATUSES, [404]),
    });
  }
  saveConsultation(id: string, body: SaveConsultationRequest) {
    return this.http.put<ConsultationDto>(`/api/consultations/${id}`, body);
  }
  prescription(id: string) {
    return this.file(`/api/consultations/${id}/prescription-pdf`, 'Esta cita no tiene una receta disponible.');
  }

  patients(search = '', page = 1) {
    return this.http.get<PatientDto[]>('/api/patients', { params: params({ search, page }) });
  }
  patient(id: string) { return this.http.get<PatientDto>(`/api/patients/${id}`); }
  savePatient(id: string | null, body: PatientRequest) {
    return id ? this.http.put<PatientDto>(`/api/patients/${id}`, body) : this.http.post<PatientDto>('/api/patients', body);
  }

  charges(appointmentId?: string, page = 1) {
    return this.http.get<ChargeDto[]>('/api/charges', { params: params({ appointmentId, page }) });
  }
  createCharge(body: CreateChargeRequest) { return this.http.post<ChargeDto>('/api/charges', body); }
  payCharge(id: string, body: PayChargeRequest) { return this.http.post<ChargeDto>(`/api/charges/${id}/pay`, body); }
  cancelCharge(id: string) { return this.http.post<ChargeDto>(`/api/charges/${id}/cancel`, null); }
  receipt(id: string) { return this.file(`/api/charges/${id}/receipt-pdf`); }
  cashSummary(filter: DateFilter) {
    return this.http.get<CashSummary>('/api/cash-register/summary', { params: params({ ...filter }) });
  }
  cashExport(format: 'csv' | 'xlsx' | 'pdf', filter: DateFilter) {
    return this.file(`/api/cash-register/summary/${format}`, '', params({ ...filter }));
  }

  organization() { return this.http.get<OrganizationDto>('/api/organization'); }
  updateOrganization(body: OrganizationRequest) { return this.http.put<OrganizationDto>('/api/organization', body); }
  doctors(page = 1) { return this.http.get<DoctorDto[]>('/api/doctors', { params: params({ page }) }); }
  createDoctor(body: CreateDoctorRequest) { return this.http.post<DoctorDto>('/api/doctors', body); }
  updateDoctor(id: string, body: DoctorSettings) { return this.http.put<DoctorDto>(`/api/doctors/${id}`, body); }
  schedule(id: string) { return this.http.get<ScheduleEntry[]>(`/api/doctors/${id}/schedule`); }
  saveSchedule(id: string, body: ReplaceScheduleRequest) { return this.http.put<ScheduleEntry[]>(`/api/doctors/${id}/schedule`, body); }
  services(page = 1) { return this.http.get<ServiceDto[]>('/api/services', { params: params({ page }) }); }
  saveService(id: string | null, body: ServiceRequest) {
    return id ? this.http.put<ServiceDto>(`/api/services/${id}`, body) : this.http.post<ServiceDto>('/api/services', body);
  }
  users(page = 1) { return this.http.get<UserDto[]>('/api/users', { params: params({ page }) }); }
  createUser(body: CreateUserRequest) { return this.http.post<UserDto>('/api/users', body); }
  deactivateUser(id: string) { return this.http.post<UserDto>(`/api/users/${id}/deactivate`, null); }
  audit(page = 1) { return this.http.get<AuditDto[]>('/api/audit-logs', { params: params({ page }) }); }

  private file(url: string, missingMessage = '', query?: HttpParams): Observable<HttpResponse<Blob>> {
    return this.http.get(url, {
      responseType: 'blob', observe: 'response', params: query,
      context: new HttpContext().set(MISSING_MESSAGE, missingMessage),
    });
  }
}
