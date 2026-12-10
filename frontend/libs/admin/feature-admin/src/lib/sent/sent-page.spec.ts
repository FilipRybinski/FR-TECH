import { TestBed } from '@angular/core/testing';

import {
  adminProviders,
  buttonByText,
  fakeApi,
  sentItem,
  settle,
} from '../testing';
import { SentPage } from './sent-page';

describe('SentPage', () => {
  it('shows what was sent and withdraws an announcement', async () => {
    const api = fakeApi();
    api.sent.mockResolvedValue({
      items: [
        sentItem(),
        sentItem({
          id: 'b1',
          kind: 'direct',
          title: 'Przerwa',
          audience: 'users',
          recipients: { total: 3, sent: 2, failed: 1, emailed: 2 },
          status: 'partial',
        }),
      ],
      nextCursor: null,
    });
    TestBed.configureTestingModule({ providers: adminProviders(api) });
    const fixture = TestBed.createComponent(SentPage);
    await settle(fixture);
    const el: HTMLElement = fixture.nativeElement;

    expect(el.textContent).toContain('Wersja 2.0');
    expect(el.textContent).toContain('2 z 3 osób');
    expect(el.textContent).toContain('Częściowo');
    // Only the public notification can be withdrawn.
    expect(
      [...el.querySelectorAll('button')].filter(
        (b) => b.textContent?.trim() === 'Wycofaj',
      ),
    ).toHaveLength(1);

    buttonByText(el, 'Wycofaj').click();
    await settle(fixture);
    expect(api.withdraw).toHaveBeenCalledWith('n1');
  });

  it('keeps table headers in place when the list is empty', async () => {
    const api = fakeApi();
    let resolve: (page: { items: never[]; nextCursor: null }) => void = () =>
      undefined;
    api.sent.mockReturnValue(new Promise((r) => (resolve = r)));
    TestBed.configureTestingModule({ providers: adminProviders(api) });
    const fixture = TestBed.createComponent(SentPage);
    // whenStable() would wait for the pending request itself.
    fixture.detectChanges();
    const el: HTMLElement = fixture.nativeElement;
    const table = el.querySelector('table');
    expect(table?.querySelector('thead')).toBeTruthy();
    expect(table?.querySelector('[role="status"]')).toBeTruthy();

    resolve({ items: [], nextCursor: null });
    await settle(fixture);
    expect(el.querySelector('table')).toBe(table);
    expect(table?.querySelector('[role="status"]')).toBeNull();
  });
});
