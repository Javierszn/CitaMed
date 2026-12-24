export type Role = 'Admin' | 'Doctor' | 'Receptionist' | 'Patient';
export type Gender = 'Unspecified' | 'Female' | 'Male' | 'Other';
export type DayOfWeek = 'Sunday' | 'Monday' | 'Tuesday' | 'Wednesday' | 'Thursday' | 'Friday' | 'Saturday';
export type AppointmentStatus = 'Scheduled' | 'Confirmed' | 'WaitingRoom' | 'InConsultation' | 'Completed' | 'Cancelled' | 'NoShow';
export type AppointmentAction = 'confirm' | 'check-in' | 'start-consultation' | 'complete' | 'cancel' | 'no-show';
export type PaymentMethod = 'Cash' | 'Card' | 'Transfer';
export type PaymentStatus = 'Pending' | 'Paid' | 'Cancelled';

export interface LoginRequest { organizationId: string; email: string; password: string; }
export interface RefreshRequest { organizationId: string; refreshToken: string; }
export interface TokenResponse extends RefreshRequest {
  accessToken: string;
  accessTokenExpiresAt: string;
  refreshTokenExpiresAt: string;
  userId: string;
  role: Role;
}

export interface OrganizationRequest { name: string; clinicAddress: string; phone: string; whatsAppPhone: string | null; }
export interface OrganizationDto extends OrganizationRequest { id: string; isActive: boolean; }
export interface SessionDto { userId: string; organizationId: string; fullName: string; organizationName: string; role: Role; hasAvatar: boolean; }
export interface ProfileDto { session: SessionDto; email: string; }
export interface ClinicContactDto { name: string; clinicAddress: string; phone: string; whatsAppPhone: string | null; whatsAppUrl: string | null; }
export interface WhatsAppLinkDto { url: string; }
export interface CreateUserRequest { email: string; password: string; fullName: string; role: Role; }
export interface UserDto extends Omit<CreateUserRequest, 'password'> { id: string; isActive: boolean; }

export interface DoctorSettings {
  specialty: string;
  professionalLicense: string;
  defaultSlotMinutes: number;
  consultationFee: number;
  colorHex: string;
  isActive: boolean;
}
export interface CreateDoctorRequest { userId: string; settings: DoctorSettings; }
export interface DoctorDto extends DoctorSettings { id: string; userId: string; fullName: string; }
export interface ScheduleEntry {
  dayOfWeek: DayOfWeek;
  startTime: string;
  endTime: string;
  breakStart: string | null;
  breakEnd: string | null;
}
export interface ReplaceScheduleRequest { entries: readonly ScheduleEntry[]; }

export interface PatientDetails {
  fullName: string;
  birthDate: string;
  gender: Gender;
  phone: string;
  whatsAppPhone: string | null;
  email: string | null;
  allergies: string | null;
  emergencyContact: string | null;
}
export interface PatientRequest { userId: string | null; details: PatientDetails; }
export interface PatientDto extends PatientDetails { id: string; userId: string | null; }

export interface ServiceRequest { name: string; price: number; isActive: boolean; }
export interface ServiceDto extends ServiceRequest { id: string; }
export interface AuditDto {
  id: string;
  userId: string | null;
  entityType: string;
  entityId: string;
  operation: string;
  changedFields: string;
  previousStatus: string | null;
  currentStatus: string | null;
  occurredAt: string;
}

export interface RescheduleAppointmentRequest { appointmentDate: string; startTime: string; endTime: string; }
export interface BookAppointmentRequest extends RescheduleAppointmentRequest {
  doctorId: string;
  patientId: string | null;
  reason: string | null;
}
export interface CancelAppointmentRequest { reason: string; }
export interface AppointmentDto extends Omit<BookAppointmentRequest, 'patientId'> {
  id: string;
  patientId: string;
  status: AppointmentStatus;
  checkedInAt: string | null;
  startedAt: string | null;
  completedAt: string | null;
  cancellationReason: string | null;
  rowVersion: string;
}
export interface SlotDto { startTime: string; endTime: string; isAvailable: boolean; }
export interface WaitingRoomEntry {
  appointmentId: string;
  turn: number;
  patient: string;
  doctor: string;
  startTime: string;
  status: AppointmentStatus;
}
export interface WaitingRoomSnapshot { date: string; entries: readonly WaitingRoomEntry[]; }

export interface VitalSigns { weightKg: number | null; heightCm: number | null; bloodPressure: string | null; temperatureC: number | null; }
export interface MedicationOrder { medication: string; dosage: string; frequency: string; duration: string; instructions: string | null; }
export interface SaveConsultationRequest {
  vitals: VitalSigns;
  chiefComplaint: string;
  clinicalNotes: string;
  diagnosis: string;
  prescription: readonly MedicationOrder[];
}
export interface ConsultationDto extends SaveConsultationRequest {
  id: string;
  appointmentId: string;
  doctorId: string;
  patientId: string;
  createdAt: string;
  updatedAt: string;
}

export interface CreateChargeRequest {
  appointmentId: string | null;
  patientId: string | null;
  doctorId: string | null;
  serviceId: string | null;
  concept: string | null;
  amount: number | null;
  method: PaymentMethod | null;
  reference: string | null;
}
export interface PayChargeRequest { method: PaymentMethod; reference: string | null; }
export interface ChargeDto extends Omit<CreateChargeRequest, 'serviceId' | 'patientId' | 'doctorId' | 'concept' | 'amount'> {
  id: string;
  patientId: string;
  doctorId: string;
  concept: string;
  amount: number;
  currency: string;
  status: PaymentStatus;
  paidAt: string | null;
  recordedByUserId: string;
  rowVersion: string;
}
export interface CashEntry { id: string; doctorId: string; doctor: string; method: PaymentMethod; amount: number; paidAt: string; }
export interface MethodTotal { method: PaymentMethod; count: number; amount: number; }
export interface DoctorTotal { doctorId: string; doctor: string; count: number; amount: number; byMethod: readonly MethodTotal[]; }
export interface CashSummary {
  from: string;
  to: string;
  currency: string;
  count: number;
  total: number;
  byMethod: readonly MethodTotal[];
  byDoctor: readonly DoctorTotal[];
  entries: readonly CashEntry[];
}

export interface DashboardTotals {
  appointments: number;
  attended: number;
  completed: number;
  cancelled: number;
  noShow: number;
  attendanceRate: number | null;
  paidAmount: number;
  pendingCount: number;
  pendingAmount: number;
}
export interface DashboardPoint { period: string; completed: number; cancelled: number; paidAmount: number; }
export interface DoctorPerformance { doctorId: string; doctor: string; totals: DashboardTotals; }
export interface UpcomingAppointment { appointmentId: string; patient: string; doctor: string; startTime: string; status: AppointmentStatus; }
export interface DashboardSummary {
  from: string;
  to: string;
  currency: string;
  granularity: 'Day' | 'Month';
  totals: DashboardTotals;
  series: readonly DashboardPoint[];
  byDoctor: readonly DoctorPerformance[];
  today: string;
  upcoming: readonly UpcomingAppointment[];
}
export interface AssistantRequest { question: string; doctorId?: string; date?: string; appointmentId?: string; }
export interface AssistantResponse { answer: string; source: 'Local' | 'Híbrido'; }

export interface DateFilter { from: string; to: string; doctorId?: string; }
export interface ProblemDetails {
  type?: string;
  title?: string;
  status?: number;
  detail?: string;
  instance?: string;
  traceId?: string;
  errors?: Record<string, string[]>;
}
