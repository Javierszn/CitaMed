import { Injectable, inject, signal } from '@angular/core';
import { HubConnection, HubConnectionBuilder, HubConnectionState, LogLevel } from '@microsoft/signalr';
import { firstValueFrom } from 'rxjs';
import { AuthService } from './auth.service';
import { ClinicApi } from './clinic-api';
import { WaitingRoomSnapshot } from './contracts';

@Injectable()
export class WaitingRoomService {
  private readonly auth = inject(AuthService);
  private readonly api = inject(ClinicApi);
  private connection?: HubConnection;
  private revision = 0;
  readonly status = signal<'En vivo' | 'Reconectando' | 'Sin conexión'>('Sin conexión');
  readonly snapshot = signal<WaitingRoomSnapshot | null>(null);
  readonly loading = signal(false);
  readonly refreshFailed = signal(false);

  async start() {
    if (this.connection && this.connection.state !== HubConnectionState.Disconnected) return;
    const connection = new HubConnectionBuilder()
      .withUrl('/hubs/waiting-room', { accessTokenFactory: () => firstValueFrom(this.auth.tokenForHub()) })
      .withAutomaticReconnect()
      .configureLogging(LogLevel.None)
      .build();
    this.connection = connection;
    connection.on('WaitingRoomUpdated', (snapshot: WaitingRoomSnapshot) => {
      if (this.connection !== connection) return;
      this.revision++;
      this.snapshot.set(snapshot);
      this.loading.set(false);
      this.refreshFailed.set(false);
    });
    connection.onreconnecting(() => {
      if (this.connection === connection) this.status.set('Reconectando');
    });
    connection.onreconnected(() => {
      if (this.connection === connection) {
        this.status.set('En vivo');
        void this.reload();
      }
    });
    connection.onclose(() => {
      if (this.connection === connection) this.status.set('Sin conexión');
    });

    this.status.set('Reconectando');
    try {
      await connection.start();
      if (this.connection === connection) {
        this.status.set('En vivo');
        await this.reload();
      }
    } catch {
      if (this.connection === connection) this.status.set('Sin conexión');
    }
  }

  async reload() {
    const request = ++this.revision;
    this.loading.set(true);
    this.refreshFailed.set(false);
    try {
      const snapshot = await firstValueFrom(this.api.waitingRoom());
      if (request === this.revision) this.snapshot.set(snapshot);
    } catch {
      if (request === this.revision) this.refreshFailed.set(true);
    }
    finally { if (request === this.revision) this.loading.set(false); }
  }

  stop() {
    const connection = this.connection;
    this.connection = undefined;
    this.revision++;
    this.snapshot.set(null);
    this.loading.set(false);
    this.refreshFailed.set(false);
    if (connection) void connection.stop().catch(() => {});
  }
}
