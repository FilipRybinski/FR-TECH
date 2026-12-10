import {
  closesAtInPast,
  emptyEventForm,
  pinMissing,
  toRequest,
} from './event-form-model';

describe('event form model', () => {
  it('builds the create request with null for empty fields', () => {
    const request = toRequest(
      { ...emptyEventForm(), name: '  Wesele  ', limit: 0 },
      false,
    );
    expect(request).toEqual({
      name: 'Wesele',
      eventDate: null,
      organizerLabel: null,
      greeting: null,
      rules: {
        closesAt: null,
        guestNameMode: 'optional',
        perDeviceLimit: null,
        allowVideos: false,
        pin: null,
        notifyOwner: true,
        keepPin: false,
      },
    });
  });

  it('keeps the current PIN when editing with an empty field', () => {
    const model = { ...emptyEventForm(), name: 'x', requirePin: true };
    expect(toRequest(model, true).rules.keepPin).toBe(true);
    expect(pinMissing(model, true)).toBe(false);
    expect(pinMissing(model, false)).toBe(true);
  });

  it('rejects a closing date in the past', () => {
    const model = {
      ...emptyEventForm(),
      autoClose: true,
      closesAt: '2020-01-01T10:00',
    };
    expect(closesAtInPast(model)).toBe(true);
    expect(closesAtInPast({ ...model, autoClose: false })).toBe(false);
  });
});
