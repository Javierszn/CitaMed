import { Component } from '@angular/core';
import { RouterOutlet } from '@angular/router';
import { ToastHost } from './shared/ui';

@Component({ selector: 'app-root', imports: [RouterOutlet, ToastHost], template: '<router-outlet /><cm-toasts />' })
export class App {}
