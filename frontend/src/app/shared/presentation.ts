import { AppointmentStatus, DayOfWeek, Gender, PaymentMethod, PaymentStatus } from '../core/contracts';

export const statuses: Record<AppointmentStatus | PaymentStatus, string> = {
  Scheduled: 'Agendada', Confirmed: 'Confirmada', WaitingRoom: 'En espera', InConsultation: 'En consulta',
  Completed: 'Completada', Cancelled: 'Cancelada', NoShow: 'No asistió', Pending: 'Pendiente', Paid: 'Pagado',
};
export const paymentNames: Record<PaymentMethod, string> = { Cash: 'Efectivo', Card: 'Tarjeta', Transfer: 'Transferencia' };
export const methods: readonly PaymentMethod[] = ['Cash', 'Card', 'Transfer'];
export const weekdays: readonly DayOfWeek[] = ['Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday', 'Sunday'];
export const dayNames: Record<DayOfWeek, string> = {
  Monday: 'Lunes', Tuesday: 'Martes', Wednesday: 'Miércoles', Thursday: 'Jueves', Friday: 'Viernes',
  Saturday: 'Sábado', Sunday: 'Domingo',
};
export const genders: Record<Gender, string> = { Unspecified: 'Sin especificar', Female: 'Femenino', Male: 'Masculino', Other: 'Otro' };

export function initials(name: string): string {
  return name.trim().split(/\s+/).slice(0, 2).map(part => part.charAt(0).toUpperCase()).join('');
}

export function nullable(text: string | null | undefined): string | null { return text?.trim() || null; }

