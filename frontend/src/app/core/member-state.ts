import { DestroyRef, Injectable, computed, effect, inject, signal, untracked } from '@angular/core';
import { AuthService } from './auth.service';
import { ClinicApi } from './clinic-api';
import { SessionDto } from './contracts';
import { value } from '../shared/state';

@Injectable({ providedIn: 'root' })
export class MemberState {
  private readonly auth = inject(AuthService);
  private readonly api = inject(ClinicApi);
  private readonly identity = computed(() => {
    const tokens = this.auth.session();
    return tokens ? `${tokens.organizationId}/${tokens.userId}` : '';
  });
  private readonly details = signal<SessionDto | null>(null);
  private readonly photo = signal('');
  private request = 0;
  readonly session = this.details.asReadonly();
  readonly avatar = this.photo.asReadonly();

  constructor() {
    effect(() => {
      const identity = this.identity();
      untracked(() => {
        this.request++;
        this.details.set(null);
        this.replacePhoto('');
        if (identity) void this.refresh();
      });
    });
    inject(DestroyRef).onDestroy(() => this.replacePhoto(''));
  }

  async refresh() {
    const identity = this.identity();
    if (!identity) return;
    const request = ++this.request;
    try {
      const session = await value(this.api.session());
      if (request !== this.request || !this.isCurrent(session)) return;
      this.details.set(session);
      if (!session.hasAvatar) {
        this.replacePhoto('');
        return;
      }

      const photo = await value(this.api.avatar());
      if (request !== this.request || !this.isCurrent(session)) return;
      this.replacePhoto(URL.createObjectURL(photo));
    } catch { /* Keep the current session data if the optional avatar is unavailable. */ }
  }

  update(session: SessionDto) {
    if (this.isCurrent(session)) this.details.set(session);
  }

  private isCurrent(session: SessionDto) {
    return this.identity() === `${session.organizationId}/${session.userId}`;
  }

  private replacePhoto(url: string) {
    if (this.photo()) URL.revokeObjectURL(this.photo());
    this.photo.set(url);
  }
}
