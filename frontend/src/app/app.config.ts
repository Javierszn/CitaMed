import { ApplicationConfig } from '@angular/core';
import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { provideRouter, withInMemoryScrolling } from '@angular/router';
import { provideIcons } from '@ng-icons/core';
import {
  lucideActivity, lucideArrowDownToLine, lucideArrowLeft, lucideArrowRight, lucideBanknote, lucideBuilding2,
  lucideCalendarClock, lucideCalendarDays, lucideCheck, lucideChevronLeft, lucideChevronRight, lucideCircleAlert,
  lucideCircleCheck, lucideClipboardList, lucideClock3, lucideCreditCard, lucideFileText, lucideHeartPulse,
  lucideInbox, lucideLayoutDashboard, lucideLogOut, lucideMenu, lucideMessageCircle, lucideMonitor, lucidePlus, lucideRadio,
  lucideRefreshCw, lucideSearch, lucideSettings, lucideShieldCheck, lucideStethoscope, lucideTrash2, lucideUsers,
  lucideUpload, lucideWallet, lucideX,
} from '@ng-icons/lucide';
import { routes } from './app.routes';
import { authInterceptor } from './core/auth.interceptor';
import { errorInterceptor } from './core/error.interceptor';

export const appConfig: ApplicationConfig = {
  providers: [
    provideHttpClient(withInterceptors([errorInterceptor, authInterceptor])),
    provideRouter(routes, withInMemoryScrolling({ scrollPositionRestoration: 'enabled' })),
    ...provideIcons({
      lucideActivity, lucideArrowDownToLine, lucideArrowLeft, lucideArrowRight, lucideBanknote, lucideBuilding2,
      lucideCalendarClock, lucideCalendarDays, lucideCheck, lucideChevronLeft, lucideChevronRight, lucideCircleAlert,
      lucideCircleCheck, lucideClipboardList, lucideClock3, lucideCreditCard, lucideFileText, lucideHeartPulse,
      lucideInbox, lucideLayoutDashboard, lucideLogOut, lucideMenu, lucideMessageCircle, lucideMonitor, lucidePlus, lucideRadio,
      lucideRefreshCw, lucideSearch, lucideSettings, lucideShieldCheck, lucideStethoscope, lucideTrash2, lucideUsers,
      lucideUpload, lucideWallet, lucideX,
    }),
  ],
};
