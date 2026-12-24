import { Role } from './contracts';

export const staff: readonly Role[] = ['Admin', 'Doctor', 'Receptionist'];
export const canCashier = (role: Role | undefined) => role === 'Admin' || role === 'Receptionist';
export const homeFor = (role?: Role) => role === 'Patient' ? '/portal' : role === 'Admin' ? '/dashboard' : role ? '/waiting-room' : '/login';
export const roleLabel: Record<Role, string> = {
  Admin: 'Administración', Doctor: 'Personal médico', Receptionist: 'Recepción', Patient: 'Paciente',
};
