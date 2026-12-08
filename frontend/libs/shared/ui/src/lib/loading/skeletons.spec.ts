import { TestBed } from '@angular/core/testing';
import { provideI18nTesting } from '@myapp/shared/util-i18n/testing';

import {
  SkeletonCards,
  SkeletonList,
  SkeletonPage,
  SkeletonTable,
} from './skeletons';

describe('skeletons', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideI18nTesting()] });
  });

  it('list: a status announced once, as many rows as asked, blocks hidden', async () => {
    const fixture = TestBed.createComponent(SkeletonList);
    fixture.componentRef.setInput('rows', 4);
    fixture.componentRef.setInput('avatar', true);
    await fixture.whenStable();
    const host: HTMLElement = fixture.nativeElement;
    expect(host.getAttribute('role')).toBe('status');
    expect(host.getAttribute('aria-busy')).toBe('true');
    expect(host.querySelector('.sr-only')?.textContent?.trim()).toBe(
      'Wczytywanie…',
    );
    expect(host.querySelectorAll('li')).toHaveLength(4);
    expect(host.querySelector('ul')?.getAttribute('aria-hidden')).toBe('true');
    // Two text lines and the avatar per row.
    expect(host.querySelectorAll('[data-slot="skeleton"]')).toHaveLength(12);
  });

  it('table: a header line and rows × columns cells', async () => {
    const fixture = TestBed.createComponent(SkeletonTable);
    fixture.componentRef.setInput('rows', 3);
    fixture.componentRef.setInput('columns', 2);
    await fixture.whenStable();
    const host: HTMLElement = fixture.nativeElement;
    expect(host.getAttribute('role')).toBe('status');
    // 2 header cells + 3 rows × 2 cells + a second line in the first cell of each row.
    expect(host.querySelectorAll('[data-slot="skeleton"]')).toHaveLength(
      2 + 3 * 2 + 3,
    );
  });

  it('cards: as many cards as asked', async () => {
    const fixture = TestBed.createComponent(SkeletonCards);
    fixture.componentRef.setInput('count', 2);
    await fixture.whenStable();
    const host: HTMLElement = fixture.nativeElement;
    expect(host.querySelectorAll('.shadow-card')).toHaveLength(2);
  });

  it('page: the side column only with aside', async () => {
    const fixture = TestBed.createComponent(SkeletonPage);
    await fixture.whenStable();
    const host: HTMLElement = fixture.nativeElement;
    expect(host.querySelectorAll('.shadow-card')).toHaveLength(3);

    fixture.componentRef.setInput('aside', false);
    await fixture.whenStable();
    expect(host.querySelectorAll('.shadow-card')).toHaveLength(2);
  });
});
