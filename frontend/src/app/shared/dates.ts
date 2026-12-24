import { Pipe, PipeTransform } from '@angular/core';

export const clinicZone = 'America/Mexico_City';
const dateKey = new Intl.DateTimeFormat('en-CA', { timeZone: clinicZone, year: 'numeric', month: '2-digit', day: '2-digit' });
const timeKey = new Intl.DateTimeFormat('es-MX', { timeZone: clinicZone, hour: '2-digit', minute: '2-digit', hourCycle: 'h23' });
const dateDisplay = new Intl.DateTimeFormat('es-MX', { timeZone: 'UTC', day: 'numeric', month: 'short', year: 'numeric' });
const longDate = new Intl.DateTimeFormat('es-MX', { timeZone: 'UTC', weekday: 'long', day: 'numeric', month: 'long', year: 'numeric' });
const dateTimeDisplay = new Intl.DateTimeFormat('es-MX', {
  timeZone: clinicZone, day: 'numeric', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit', hourCycle: 'h23',
});
const money = new Intl.NumberFormat('es-MX', { style: 'currency', currency: 'MXN', currencyDisplay: 'symbol' });

export function clinicDate(now = new Date()): string {
  const parts = Object.fromEntries(dateKey.formatToParts(now).map(part => [part.type, part.value]));
  return `${parts['year']}-${parts['month']}-${parts['day']}`;
}

export function clinicTime(now = new Date()): string { return timeKey.format(now); }

export function addDays(date: string, days: number): string {
  const value = new Date(`${date}T00:00:00Z`);
  value.setUTCDate(value.getUTCDate() + days);
  return value.toISOString().slice(0, 10);
}

export function dayCount(from: string, to: string): number {
  return Math.round((Date.parse(`${to}T00:00Z`) - Date.parse(`${from}T00:00Z`)) / 86_400_000) + 1;
}

@Pipe({ name: 'mxn' })
export class MxnPipe implements PipeTransform {
  transform(value: number | null | undefined): string { return value == null ? '—' : money.format(value); }
}

@Pipe({ name: 'clinicDate' })
export class ClinicDatePipe implements PipeTransform {
  transform(value: string | null | undefined, style: 'short' | 'long' | 'datetime' = 'short'): string {
    if (!value) return '—';
    const date = new Date(style === 'datetime' ? value : `${value}T00:00:00Z`);
    if (!Number.isFinite(date.valueOf())) return '—';
    const text = (style === 'long' ? longDate : style === 'datetime' ? dateTimeDisplay : dateDisplay).format(date);
    return style === 'long' ? text.replace(/^./u, letter => letter.toLocaleUpperCase('es-MX')) : text;
  }
}

@Pipe({ name: 'clockTime' })
export class ClockTimePipe implements PipeTransform {
  transform(value: string | null | undefined): string { return value?.slice(0, 5) || '—'; }
}
