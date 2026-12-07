import { HttpErrorResponse } from '@angular/common/http';

import { guestErrorDetails } from './photo-drop-public-api';

describe('guestErrorDetails', () => {
  it('reads the event name and PIN attempts from a guest error', () => {
    const error = new HttpErrorResponse({
      status: 401,
      error: {
        code: 'INVALID_PIN',
        reason: 'x',
        attemptsLeft: 3,
        eventName: 'Wesele',
      },
    });
    expect(guestErrorDetails(error)).toEqual({
      attemptsLeft: 3,
      eventName: 'Wesele',
    });
  });

  it('gives nothing for other errors', () => {
    expect(guestErrorDetails(new Error('x'))).toEqual({});
    expect(guestErrorDetails(new HttpErrorResponse({ status: 0 }))).toEqual({});
  });
});
