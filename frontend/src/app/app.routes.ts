import { inject } from '@angular/core';
import { Routes } from '@angular/router';
import { staff } from './core/access';
import { authGuard, guestGuard } from './core/auth.guard';
import { AuthService } from './core/auth.service';
import { roleGuard } from './core/role.guard';

export const routes: Routes = [
  { path: '', pathMatch: 'full', redirectTo: () => inject(AuthService).landing() },
  { path: 'login', title: 'Iniciar sesión · CitaMed', canActivate: [guestGuard],
    loadComponent: () => import('./features/auth/login').then(m => m.LoginPage) },
  { path: 'not-found', title: 'Página no encontrada · CitaMed',
    loadComponent: () => import('./features/not-found/not-found').then(m => m.NotFoundPage) },
  {
    path: '', canActivateChild: [authGuard], loadComponent: () => import('./core/shell').then(m => m.Shell),
    children: [
      { path: 'dashboard', title: 'Resumen · CitaMed', canActivate: [roleGuard], data: { roles: staff, label: 'Resumen' },
        loadComponent: () => import('./features/dashboard/dashboard').then(m => m.DashboardPage) },
      { path: 'profile', title: 'Mi perfil · CitaMed', data: { label: 'Mi perfil' },
        loadComponent: () => import('./features/profile/profile').then(m => m.ProfilePage) },
      { path: 'waiting-room', title: 'Sala de espera · CitaMed', canActivate: [roleGuard], data: { roles: staff, label: 'Sala de espera' },
        loadComponent: () => import('./features/waiting-room/waiting-room').then(m => m.WaitingRoomPage) },
      { path: 'appointments', title: 'Agenda · CitaMed', canActivate: [roleGuard], data: { roles: staff, label: 'Agenda' },
        loadComponent: () => import('./features/appointments/appointments').then(m => m.AppointmentsPage) },
      { path: 'consultations/:appointmentId', title: 'Consulta médica · CitaMed', canActivate: [roleGuard], data: { roles: ['Doctor'], label: 'Consulta médica' },
        loadComponent: () => import('./features/consultations/consultation').then(m => m.ConsultationPage) },
      { path: 'patients', title: 'Pacientes · CitaMed', canActivate: [roleGuard], data: { roles: staff, label: 'Pacientes' },
        loadComponent: () => import('./features/patients/patients').then(m => m.PatientsPage) },
      { path: 'cash-register', title: 'Caja · CitaMed', canActivate: [roleGuard], data: { roles: staff, label: 'Caja' },
        loadComponent: () => import('./features/cash-register/cash-register').then(m => m.CashRegisterPage) },
      { path: 'admin', title: 'Administración · CitaMed', canActivate: [roleGuard], data: { roles: ['Admin'], label: 'Administración' },
        loadComponent: () => import('./features/admin/admin').then(m => m.AdminPage) },
      { path: 'audit', title: 'Auditoría · CitaMed', canActivate: [roleGuard], data: { roles: ['Admin'], label: 'Auditoría' },
        loadComponent: () => import('./features/admin/audit').then(m => m.AuditPage) },
      { path: 'portal', title: 'Mi portal · CitaMed', canActivate: [roleGuard], data: { roles: ['Patient'], label: 'Mi portal' },
        loadComponent: () => import('./features/patient-portal/portal').then(m => m.PortalPage) },
    ],
  },
  { path: '**', redirectTo: 'not-found' },
];
