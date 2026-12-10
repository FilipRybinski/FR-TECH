import { TestBed } from '@angular/core/testing';

import { adminProviders, buttonByText, fakeApi, settle } from '../testing';
import { ComposePage } from './compose-page';

function type(el: HTMLElement, id: string, value: string): void {
  const field = el.querySelector<HTMLInputElement | HTMLTextAreaElement>(
    `#${id}`,
  );
  if (!field) throw new Error(`no #${id}`);
  field.value = value;
  field.dispatchEvent(new Event('input'));
}

describe('ComposePage', () => {
  afterEach(() => history.replaceState(null, ''));

  it('sends a message to the recipients handed over by the user list', async () => {
    history.replaceState(
      {
        recipients: [
          { id: 'u1', name: 'Anna Nowak', email: 'anna@example.com' },
        ],
      },
      '',
    );
    const api = fakeApi();
    api.sendDirectBatch.mockResolvedValue({
      batchId: 'b1',
      sent: ['u1'],
      failed: [{ recipientId: 'x', code: 'RECIPIENT_NOT_FOUND' }],
    });
    TestBed.configureTestingModule({ providers: adminProviders(api) });
    const fixture = TestBed.createComponent(ComposePage);
    await settle(fixture);
    const el: HTMLElement = fixture.nativeElement;
    expect(el.textContent).toContain('Anna Nowak');

    type(el, 'compose-title', 'Przerwa techniczna');
    type(el, 'compose-text', 'Jutro o 22:00');
    await settle(fixture);
    buttonByText(el, 'Wyślij wiadomość').click();
    await settle(fixture);

    expect(api.sendDirectBatch).toHaveBeenCalledWith({
      recipientIds: ['u1'],
      title: 'Przerwa techniczna',
      text: 'Jutro o 22:00',
      link: null,
      sendEmail: true,
    });
    expect(el.textContent).toContain('Wiadomość dotarła do 1 osób.');
    expect(el.textContent).toContain('Nie znaleziono 1 kont');
  });

  it('needs at least one recipient for a direct message', async () => {
    const api = fakeApi();
    TestBed.configureTestingModule({ providers: adminProviders(api) });
    const fixture = TestBed.createComponent(ComposePage);
    await settle(fixture);
    const el: HTMLElement = fixture.nativeElement;
    type(el, 'compose-title', 'T');
    type(el, 'compose-text', 'X');
    await settle(fixture);
    buttonByText(el, 'Wyślij wiadomość').click();
    await settle(fixture);
    expect(api.sendDirectBatch).not.toHaveBeenCalled();
    expect(el.textContent).toContain('Wybierz co najmniej jedną osobę.');
  });

  it('publishes an update for everyone after confirmation', async () => {
    const api = fakeApi();
    TestBed.configureTestingModule({ providers: adminProviders(api) });
    const fixture = TestBed.createComponent(ComposePage);
    fixture.componentRef.setInput('type', 'update');
    await settle(fixture);
    const el: HTMLElement = fixture.nativeElement;
    type(el, 'compose-title', 'Wersja 2.0');
    type(el, 'compose-text', 'Nowości');
    await settle(fixture);
    buttonByText(el, 'Opublikuj aktualizację').click();
    await settle(fixture);
    expect(api.createAnnouncement).toHaveBeenCalledWith({
      type: 'update',
      title: 'Wersja 2.0',
      text: 'Nowości',
      link: null,
      expiresAt: null,
    });
  });
});
