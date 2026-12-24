import { HttpErrorResponse } from '@angular/common/http';
import { problemMessage } from './error.interceptor';

describe('RFC 7807 messages', () => {
  it('reads a conflict body sent as a Blob during a download', async () => {
    const error = new HttpErrorResponse({
      status: 409,
      error: new Blob([JSON.stringify({ status: 409, detail: 'El horario se empalma con otra cita.' })], {
        type: 'application/problem+json',
      }),
    });
    expect(await problemMessage(error)).toBe('El horario se empalma con otra cita.');
  });

  it('describes an unavailable prescription without exposing server internals', async () => {
    const error = new HttpErrorResponse({ status: 404 });
    expect(await problemMessage(error, 'Esta cita no tiene una receta disponible.'))
      .toBe('Esta cita no tiene una receta disponible.');
  });
});
