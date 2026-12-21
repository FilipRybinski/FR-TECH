import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AccountApi } from '@fr-tech/account/data-access';
import { provideI18nTesting } from '@fr-tech/shared/util-i18n/testing';
import { provideTanStackQuery, QueryClient } from '@tanstack/angular-query';

import dashboardPl from '../../i18n/pl.json';
import { TwoFactorBanner } from './two-factor-banner';

const pending = {
  id: 'r1',
  mode: 'untrusted',
  requestedAt: '2026-12-16T10:00:00Z',
  deadlineAt: '2026-12-30T10:00:00Z',
};

describe('TwoFactorBanner', () => {
  const api = { twoFactorDisable: vi.fn(), cancelTwoFactorDisable: vi.fn() };

  beforeEach(() => {
    api.twoFactorDisable.mockReset();
    api.cancelTwoFactorDisable.mockReset();
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        provideTanStackQuery(() => new QueryClient()),
        provideI18nTesting({ dashboard: dashboardPl }),
        { provide: AccountApi, useValue: api },
      ],
    });
  });

  async function render() {
    const fixture = TestBed.createComponent(TwoFactorBanner);
    await fixture.whenStable();
    fixture.detectChanges();
    const el: HTMLElement = fixture.nativeElement;
    return { fixture, el };
  }

  it('shows nothing without a waiting request', async () => {
    api.twoFactorDisable.mockResolvedValue(null);
    const { el } = await render();
    expect(el.querySelector('[data-testid="two-factor-banner"]')).toBeNull();
  });

  it('shows the deadline and cancels; the banner disappears', async () => {
    api.twoFactorDisable.mockResolvedValueOnce(pending);
    api.twoFactorDisable.mockResolvedValue(null);
    api.cancelTwoFactorDisable.mockResolvedValue(undefined);
    const { fixture, el } = await render();
    const banner = el.querySelector('[data-testid="two-factor-banner"]');
    expect(banner?.textContent).toContain('Trwa prośba o wyłączenie');
    expect(
      banner?.querySelector('a[href="/app/settings/security"]'),
    ).not.toBeNull();
    el.querySelector('button')?.click();
    await fixture.whenStable();
    fixture.detectChanges();
    expect(api.cancelTwoFactorDisable).toHaveBeenCalled();
    expect(el.querySelector('[data-testid="two-factor-banner"]')).toBeNull();
  });

  it('keeps the banner when cancelling fails', async () => {
    api.twoFactorDisable.mockResolvedValue(pending);
    api.cancelTwoFactorDisable.mockRejectedValue(new Error('boom'));
    const { fixture, el } = await render();
    el.querySelector('button')?.click();
    await fixture.whenStable();
    fixture.detectChanges();
    expect(
      el.querySelector('[data-testid="two-factor-banner"]'),
    ).not.toBeNull();
  });
});
