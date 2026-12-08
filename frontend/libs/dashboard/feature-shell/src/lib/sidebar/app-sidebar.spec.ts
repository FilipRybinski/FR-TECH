import type { IdentityDto } from '@myapp/shared/util-api-contracts/identity/types';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { AuthStore } from '@myapp/auth/data-access';
import { DashboardLayoutStore } from '@myapp/dashboard/data-access-layout';
import { FeatureFlags } from '@myapp/shared/data-access-feature-flags';
import { provideI18nTesting } from '@myapp/shared/util-i18n/testing';

import dashboardPl from '../../i18n/pl.json';
import { AppSidebar } from './app-sidebar';

const user: IdentityDto = {
  id: '7d1f6c1e-0000-4000-8000-000000000001',
  email: 'ala@example.pl',
  name: 'Ala',
  surname: 'Kowalska',
  preferences: {
    theme: 'light',
    language: 'pl',
    emailNotifications: false,
    textScale: 'md',
  },
  role: 'User',
  deniedModules: [],
  googleLinked: false,
  hasPassword: true,
  twoFactorEnabled: false,
};

/** The element of the routed component. */
function routeElement(harness: RouterTestingHarness): HTMLElement {
  const element = harness.routeNativeElement;
  if (!element) {
    throw new Error('no routed component');
  }
  return element;
}

describe('AppSidebar', () => {
  const store = {
    user: signal<IdentityDto | null>(user),
    isAdmin: signal<boolean>(false),
    deniedModules: signal<readonly string[]>([]),
    logout: vi.fn(async () => store.user.set(null)),
  };
  const management = signal<boolean>(true);
  const flags = { enabled: () => management };
  const pinned = signal<ReadonlySet<string>>(new Set());
  const layout = {
    loaded: signal(true),
    pinnedKeys: pinned,
    ensureLoaded: vi.fn(async () => undefined),
    toggle: vi.fn((key: string) =>
      pinned.update((keys) => {
        const next = new Set(keys);
        if (next.has(key)) next.delete(key);
        else next.add(key);
        return next;
      }),
    ),
  };

  beforeEach(() => {
    store.user.set(user);
    store.isAdmin.set(false);
    store.deniedModules.set([]);
    management.set(true);
    pinned.set(new Set());
    TestBed.configureTestingModule({
      providers: [
        provideRouter([
          { path: 'app/:module', component: AppSidebar },
          { path: '', children: [] },
        ]),
        provideI18nTesting({ dashboard: dashboardPl }),
        { provide: AuthStore, useValue: store },
        { provide: FeatureFlags, useValue: flags },
        { provide: DashboardLayoutStore, useValue: layout },
      ],
    });
  });

  it('lists Pulpit and the modules from the registry, marking the active one', async () => {
    const harness = await RouterTestingHarness.create('/app/photo-drop');
    const el = routeElement(harness);
    const hrefs = [...el.querySelectorAll('nav a')].map((a) =>
      a.getAttribute('href'),
    );
    expect(hrefs).toEqual(['/app/dashboard', '/app/photo-drop']);
    const active = el.querySelector('nav a[aria-current="page"]');
    expect(active?.textContent?.trim()).toBe('Zbiórka zdjęć');
  });

  it('shows the admin module to administrators and its links only inside the panel', async () => {
    store.isAdmin.set(true);
    const harness = await RouterTestingHarness.create('/app/photo-drop');
    const el = routeElement(harness);
    const hrefs = () =>
      [...el.querySelectorAll('nav a')].map((a) => a.getAttribute('href'));
    expect(hrefs()).toContain('/app/admin');
    expect(hrefs()).not.toContain('/app/admin/users');

    await harness.navigateByUrl('/app/admin');
    expect(hrefs()).toContain('/app/admin/users');

    management.set(false);
    harness.detectChanges();
    expect(hrefs()).not.toContain('/app/admin');
  });

  it('hides a module and the dashboard the administrator took away', async () => {
    store.deniedModules.set(['dashboard', 'photo-drop']);
    const harness = await RouterTestingHarness.create('/app/photo-drop');
    const el = routeElement(harness);
    expect(el.querySelectorAll('nav a')).toHaveLength(0);
    expect(el.querySelector('button[aria-pressed]')).toBeNull();
  });

  it('pins a module to the dashboard and unpins it', async () => {
    const harness = await RouterTestingHarness.create('/app/photo-drop');
    const el = routeElement(harness);
    const pin = el.querySelector<HTMLButtonElement>('button[aria-pressed]');
    expect(pin?.getAttribute('aria-label')).toBe(
      'Przypnij do pulpitu: Zbiórka zdjęć',
    );
    expect(pin?.getAttribute('aria-pressed')).toBe('false');
    expect(el.textContent).toContain('Pinezka dodaje moduł na pulpit');

    pin?.click();
    harness.detectChanges();
    expect(layout.toggle).toHaveBeenCalledWith('photo-drop');
    expect(pin?.getAttribute('aria-pressed')).toBe('true');
    expect(pin?.getAttribute('aria-label')).toBe(
      'Odepnij z pulpitu: Zbiórka zdjęć',
    );
  });

  it('shows the signed-in user and signs out', async () => {
    const harness = await RouterTestingHarness.create('/app/dashboard');
    const el = routeElement(harness);
    expect(el.textContent).toContain('Ala Kowalska');
    expect(el.textContent).toContain('ala@example.pl');

    el.querySelector<HTMLButtonElement>(
      'button[aria-label="Wyloguj się"]',
    )?.click();
    await harness.fixture.whenStable();
    expect(store.logout).toHaveBeenCalled();
    expect(TestBed.inject(Router).url).toBe('/');
  });

  it('has no collapse button unless collapsible (mobile sheet)', async () => {
    const harness = await RouterTestingHarness.create('/app/dashboard');
    const el = routeElement(harness);
    expect(el.querySelector('button[aria-label="Zwiń menu"]')).toBeNull();
  });

  it('collapses to icons with titles and expands again', async () => {
    const fixture = TestBed.createComponent(AppSidebar);
    fixture.componentRef.setInput('collapsible', true);
    await fixture.whenStable();
    const el: HTMLElement = fixture.nativeElement;
    expect(el.textContent).toContain('Nawigacja');
    expect(el.textContent).toContain('Ala Kowalska');

    const toggle = el.querySelector<HTMLButtonElement>(
      'button[aria-label="Zwiń menu"]',
    );
    expect(toggle?.getAttribute('aria-expanded')).toBe('true');
    toggle?.click();
    await fixture.whenStable();

    expect(fixture.componentInstance.collapsed()).toBe(true);
    expect(el.textContent).not.toContain('Nawigacja');
    expect(el.textContent).not.toContain('Ala Kowalska');
    const photos = el.querySelector('nav a[href="/app/photo-drop"]');
    expect(photos?.getAttribute('title')).toBe('Zbiórka zdjęć');
    expect(photos?.getAttribute('aria-label')).toBe('Zbiórka zdjęć');
    expect(photos?.textContent?.trim()).toBe('');

    const expand = el.querySelector<HTMLButtonElement>(
      'button[aria-label="Rozwiń menu"]',
    );
    expect(expand?.getAttribute('aria-expanded')).toBe('false');
    expand?.click();
    await fixture.whenStable();
    expect(fixture.componentInstance.collapsed()).toBe(false);
    expect(el.textContent).toContain('Nawigacja');
  });
});
