import { TestBed } from '@angular/core/testing';

import {
  adminProviders,
  buttonByText,
  fakeApi,
  listItem,
  settle,
} from '../testing';
import { UsersPage } from './users-page';

const counts = { all: 2, active: 1, pending: 1, blocked: 0, deleted: 0 };

function setup() {
  const api = fakeApi();
  api.listUsers.mockImplementation(async () => ({
    items: [
      listItem(),
      listItem({
        id: 'u2',
        name: 'Jan',
        email: 'jan@example.com',
        status: 'pending',
        initials: 'JN',
      }),
    ],
    nextCursor: null,
    total: 2,
    counts,
  }));
  api.bulk.mockResolvedValue({
    succeeded: ['u1'],
    failed: [
      { id: 'u2', code: 'CANNOT_MODIFY_YOURSELF', reason: 'Nie możesz.' },
    ],
  });
  TestBed.configureTestingModule({ providers: adminProviders(api) });
  return api;
}

describe('UsersPage', () => {
  it('keeps the table in place when loading finds no users', async () => {
    const api = setup();
    const emptyPage = {
      items: [],
      nextCursor: null,
      total: 0,
      counts: { all: 0, active: 0, pending: 0, blocked: 0, deleted: 0 },
    };
    let resolve: (page: typeof emptyPage) => void = () => undefined;
    api.listUsers.mockReturnValue(new Promise((done) => (resolve = done)));
    const fixture = TestBed.createComponent(UsersPage);
    fixture.detectChanges();

    const page: HTMLElement = fixture.nativeElement;
    const table = page.querySelector('table');
    expect(table?.querySelector('thead')).toBeTruthy();
    expect(table?.querySelector('[role="status"]')).toBeTruthy();

    resolve(emptyPage);
    await settle(fixture);

    expect(page.querySelector('table')).toBe(table);
    expect(table?.querySelector('[role="status"]')).toBeNull();
    expect(table?.querySelector('tbody')?.textContent).toContain(
      'Nie znaleziono użytkowników.',
    );
  });

  it('lists the accounts with their status and the tab counters', async () => {
    setup();
    const fixture = TestBed.createComponent(UsersPage);
    await settle(fixture);
    const el: HTMLElement = fixture.nativeElement;
    expect(el.textContent).toContain('Anna Nowak');
    expect(el.textContent).toContain('Niepotwierdzone');
    expect(el.textContent).toContain('Niepotwierdzone konta: 1');
    expect(el.textContent).toContain('Wyświetlono 2 z 2');
  });

  it('asks the backend for the chosen tab', async () => {
    const api = setup();
    const fixture = TestBed.createComponent(UsersPage);
    await settle(fixture);
    const el: HTMLElement = fixture.nativeElement;
    [...el.querySelectorAll<HTMLButtonElement>('[role="tab"]')]
      .find((b) => b.textContent?.includes('Zablokowani'))
      ?.click();
    await settle(fixture);
    expect(api.listUsers).toHaveBeenCalledWith(
      { query: '', status: 'blocked', role: null },
      null,
    );
  });

  it('blocks the selected accounts after confirmation', async () => {
    const api = setup();
    const fixture = TestBed.createComponent(UsersPage);
    await settle(fixture);
    const el: HTMLElement = fixture.nativeElement;
    [...el.querySelectorAll('app-check-box')]
      .find((box) => box.textContent?.includes('Zaznacz wszystkich na liście'))
      ?.querySelector<HTMLInputElement>('input[type="checkbox"]')
      ?.click();
    await settle(fixture);
    expect(el.textContent).toContain('Zaznaczono: 2');

    buttonByText(el, 'Zablokuj').click();
    await settle(fixture);
    expect(api.bulk).toHaveBeenCalledWith('block', ['u1', 'u2'], {
      until: null,
      reason: null,
      showReason: false,
    });
  });

  it('confirms an unconfirmed account from its row', async () => {
    const api = setup();
    const fixture = TestBed.createComponent(UsersPage);
    await settle(fixture);
    buttonByText(fixture.nativeElement, 'Potwierdź konto ręcznie').click();
    await settle(fixture);
    expect(api.confirmEmail).toHaveBeenCalledWith('u2');
  });
});
