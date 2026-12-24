import { Injectable, signal } from '@angular/core';

interface Toast { id: number; tone: 'error' | 'success'; message: string; }
@Injectable({ providedIn: 'root' })
export class ToastService {
  private id = 0;
  private readonly stack = signal<Toast[]>([]);
  readonly items = this.stack.asReadonly();

  success(message: string) { this.push('success', message); }
  error(message: string) { this.push('error', message); }
  dismiss(id: number) { this.stack.update(items => items.filter(item => item.id !== id)); }

  private push(tone: Toast['tone'], message: string) {
    if (this.items().some(item => item.message === message)) return;
    const id = ++this.id;
    this.stack.update(items => [...items.slice(-3), { id, tone, message }]);
    setTimeout(() => this.dismiss(id), tone === 'error' ? 8000 : 4500);
  }
}
