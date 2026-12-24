import { Component, inject, input, signal } from '@angular/core';
import { NgIcon } from '@ng-icons/core';
import { ClinicApi } from '../core/clinic-api';
import { Actions, value } from './state';
import { ActionButton } from './ui';

@Component({
  selector: 'cm-whatsapp',
  imports: [ActionButton, NgIcon],
  providers: [Actions],
  template: `
    @if (link(); as href) {
      <a class="btn quiet" [href]="href" target="_blank" rel="noopener noreferrer"><ng-icon name="lucideMessageCircle" /> Abrir WhatsApp</a>
    } @else {
      <cm-action variant="quiet" icon="lucideMessageCircle" [busy]="actions.busy('whatsapp')" (pressed)="open()">WhatsApp</cm-action>
    }
  `,
})
export class WhatsAppButton {
  readonly appointmentId = input.required<string>();
  private readonly api = inject(ClinicApi);
  protected readonly actions = inject(Actions);
  protected readonly link = signal('');

  open() {
    if (this.actions.busy('whatsapp')) return;
    const tab = window.open('about:blank', '_blank');
    if (tab) tab.opener = null;
    void this.actions.run('whatsapp', async () => {
      try {
        const { url } = await value(this.api.appointmentWhatsApp(this.appointmentId()));
        if (tab && !tab.closed) tab.location.replace(url);
        else this.link.set(url);
      } catch (error) {
        tab?.close();
        throw error;
      }
    });
  }
}
