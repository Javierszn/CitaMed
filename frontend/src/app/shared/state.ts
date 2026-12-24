import { Injectable, signal } from '@angular/core';
import { HttpResponse } from '@angular/common/http';
import { Observable, firstValueFrom } from 'rxjs';

export const value = firstValueFrom;

export class ViewData<T> {
  private request = 0;
  readonly data;
  readonly loading = signal(false);
  readonly failed = signal(false);

  constructor(private readonly initial: T) {
    this.data = signal(initial);
  }

  async load(fetch: () => Promise<T>, clear = false) {
    const request = ++this.request;
    this.loading.set(true);
    this.failed.set(false);
    if (clear) this.data.set(this.initial);
    try {
      const result = await fetch();
      if (request === this.request) this.data.set(result);
    } catch {
      if (request === this.request) this.failed.set(true);
    } finally {
      if (request === this.request) this.loading.set(false);
    }
  }

  reset() {
    this.request++;
    this.data.set(this.initial);
    this.loading.set(false);
    this.failed.set(false);
  }
}

@Injectable()
export class Actions {
  private readonly pending = signal(new Set<string>());
  busy(key: string) { return this.pending().has(key); }
  any(prefix: string) { return [...this.pending()].some(key => key.startsWith(prefix)); }

  async run(key: string, callback: () => Promise<void>) {
    if (this.busy(key)) return;
    this.pending.update(keys => new Set(keys).add(key));
    try { await callback(); }
    catch { /* Request failures are surfaced by the interceptor or the calling form. */ }
    finally {
      this.pending.update(keys => {
        const result = new Set(keys);
        result.delete(key);
        return result;
      });
    }
  }
}

export async function saveFile(source: Observable<HttpResponse<Blob>>, fallback: string) {
  const response = await value(source);
  if (!response.body) return;
  const disposition = response.headers.get('Content-Disposition') ?? '';
  const extended = /filename\*=UTF-8''([^;]+)/i.exec(disposition)?.[1];
  const plain = /filename="?([^";]+)"?/i.exec(disposition)?.[1];
  let name = plain?.trim() || fallback;
  if (extended) {
    try { name = decodeURIComponent(extended); } catch { /* Use the fallback name. */ }
  }
  const url = URL.createObjectURL(response.body);
  const anchor = document.createElement('a');
  anchor.href = url;
  anchor.download = name.replace(/[/\\]/g, '_');
  document.body.append(anchor);
  anchor.click();
  anchor.remove();
  setTimeout(() => URL.revokeObjectURL(url), 1000);
}
