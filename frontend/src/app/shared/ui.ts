import { AfterViewInit, Component, ElementRef, computed, inject, input, output, viewChild } from '@angular/core';
import { NgIcon } from '@ng-icons/core';
import { pageSize } from '../core/clinic-api';
import { SlotDto } from '../core/contracts';
import { ClockTimePipe } from './dates';
import { statuses } from './presentation';
import { ToastService } from './toast.service';

@Component({
  selector: 'cm-brand', imports: [NgIcon],
  template: `<span class="brand"><span class="brand-mark"><ng-icon name="lucideHeartPulse" /></span><span>Cita<span class="brand-accent">Med</span></span></span>`,
})
export class Brand {}

@Component({
  selector: 'cm-action', imports: [NgIcon],
  template: `<button [type]="type()" [class]="'btn ' + variant()" [disabled]="busy() || disabled()" [attr.aria-busy]="busy()" (click)="pressed.emit()">
    @if (busy()) { <span class="spinner" aria-hidden="true"></span> }
    @else if (icon()) { <ng-icon [name]="icon()" aria-hidden="true" /> }
    <ng-content />
  </button>`,
})
export class ActionButton {
  readonly type = input<'button' | 'submit'>('button');
  readonly variant = input<'primary' | 'secondary' | 'quiet' | 'danger'>('secondary');
  readonly icon = input('');
  readonly busy = input(false);
  readonly disabled = input(false);
  readonly pressed = output<void>();
}

@Component({
  selector: 'cm-status',
  template: `<span class="badge" [attr.data-status]="status()"><span aria-hidden="true"></span>{{ label() }}</span>`,
})
export class StatusBadge {
  readonly status = input.required<string>();
  readonly label = computed(() => statuses[this.status() as keyof typeof statuses] ?? this.status());
}

@Component({
  selector: 'cm-kpi', imports: [NgIcon],
  template: `<article class="kpi">
    <div class="kpi-text"><span>{{ label() }}</span><strong>{{ amount() }}</strong>@if (detail()) { <small>{{ detail() }}</small> }</div>
    <span class="kpi-icon" [attr.data-tone]="tone()"><ng-icon [name]="icon()" /></span>
  </article>`,
})
export class KpiCard {
  readonly label = input.required<string>();
  readonly amount = input.required<string | number>();
  readonly detail = input('');
  readonly icon = input.required<string>();
  readonly tone = input('teal');
}

@Component({
  selector: 'cm-pagination', imports: [ActionButton],
  template: `<div class="pagination">
    <span>Página {{ page() }} · {{ count() }} {{ count() === 1 ? 'resultado' : 'resultados' }}</span>
    <div class="flex flex-wrap gap-2">
      <cm-action icon="lucideChevronLeft" [disabled]="page() <= 1 || busy()" (pressed)="change.emit(page() - 1)">Anterior</cm-action>
      <cm-action icon="lucideChevronRight" [disabled]="count() < pageSize || busy() || page() === 10000" (pressed)="change.emit(page() + 1)">Siguiente</cm-action>
    </div>
  </div>`,
})
export class Paginator {
  readonly page = input.required<number>();
  readonly count = input.required<number>();
  readonly busy = input(false);
  readonly change = output<number>();
  protected readonly pageSize = pageSize;
}

@Component({
  selector: 'cm-empty', imports: [NgIcon],
  template: `<div class="empty"><span><ng-icon [name]="icon()" /></span><strong>{{ title() }}</strong>@if (detail()) { <p>{{ detail() }}</p> }</div>`,
})
export class EmptyState {
  readonly title = input.required<string>();
  readonly detail = input('');
  readonly icon = input('lucideInbox');
}

@Component({
  selector: 'cm-load-state', imports: [EmptyState],
  template: `
    @if (loading()) { <div class="loading" role="status"><span class="spinner" aria-hidden="true"></span> Cargando…</div> }
    @else if (failed()) { <cm-empty icon="lucideCircleAlert" title="No se pudieron cargar los datos" detail="Actualiza o cambia el filtro para volver a intentar." /> }
    @else { <ng-content /> }
  `,
})
export class LoadState {
  readonly loading = input(false);
  readonly failed = input(false);
}

@Component({
  selector: 'cm-modal', imports: [NgIcon],
  template: `<dialog #dialog class="modal" [class.wide]="wide()" [attr.aria-label]="title()" (cancel)="cancel($event)">
    <header><div><h2>{{ title() }}</h2>@if (detail()) { <p>{{ detail() }}</p> }</div>
    <button class="icon-button" type="button" aria-label="Cerrar" [disabled]="locked()" (click)="closed.emit()"><ng-icon name="lucideX" /></button></header>
    <ng-content />
  </dialog>`,
})
export class Modal implements AfterViewInit {
  readonly title = input.required<string>();
  readonly detail = input('');
  readonly wide = input(false);
  readonly locked = input(false);
  readonly closed = output<void>();
  private readonly dialog = viewChild.required<ElementRef<HTMLDialogElement>>('dialog');

  ngAfterViewInit() { this.dialog().nativeElement.showModal(); }
  cancel(event: Event) {
    event.preventDefault();
    if (!this.locked()) this.closed.emit();
  }
}

@Component({
  selector: 'cm-confirm', imports: [Modal, ActionButton],
  template: `<cm-modal [title]="title()" [detail]="detail()" [locked]="busy()" (closed)="dismiss.emit()">
    <div class="modal-actions">
      <cm-action [disabled]="busy()" (pressed)="dismiss.emit()">Volver</cm-action>
      <cm-action variant="danger" [busy]="busy()" (pressed)="accept.emit()">{{ label() }}</cm-action>
    </div>
  </cm-modal>`,
})
export class ConfirmDialog {
  readonly title = input.required<string>();
  readonly detail = input.required<string>();
  readonly label = input('Confirmar');
  readonly busy = input(false);
  readonly accept = output<void>();
  readonly dismiss = output<void>();
}

@Component({
  selector: 'cm-slots', imports: [ClockTimePipe, LoadState, EmptyState],
  template: `<cm-load-state [loading]="loading()" [failed]="failed()">
    @if (slots().length === 0) { <cm-empty title="No hay turnos en esta fecha" icon="lucideCalendarDays" /> }
    @else {
      <div class="slot-grid" aria-label="Horarios disponibles">
        @for (slot of slots(); track slot.startTime) {
          <button type="button" class="slot" [class.selected]="slot.startTime === selected()" [disabled]="!slot.isAvailable"
            [attr.aria-pressed]="slot.startTime === selected()" (click)="choose.emit(slot)">
            <strong>{{ slot.startTime | clockTime }}</strong><span>{{ slot.isAvailable ? 'Disponible' : 'Ocupado' }}</span>
          </button>
        }
      </div>
    }
  </cm-load-state>`,
})
export class SlotPicker {
  readonly slots = input.required<readonly SlotDto[]>();
  readonly selected = input('');
  readonly loading = input(false);
  readonly failed = input(false);
  readonly choose = output<SlotDto>();
}

@Component({
  selector: 'cm-toasts', imports: [NgIcon],
  template: `<div class="toasts" aria-label="Notificaciones">
    @for (toast of toasts.items(); track toast.id) {
      <div class="toast" [attr.data-tone]="toast.tone" [attr.role]="toast.tone === 'error' ? 'alert' : 'status'">
        <ng-icon [name]="toast.tone === 'error' ? 'lucideCircleAlert' : 'lucideCircleCheck'" />
        <span>{{ toast.message }}</span>
        <button class="icon-button" type="button" aria-label="Cerrar aviso" (click)="toasts.dismiss(toast.id)"><ng-icon name="lucideX" /></button>
      </div>
    }
  </div>`,
})
export class ToastHost { protected readonly toasts = inject(ToastService); }
