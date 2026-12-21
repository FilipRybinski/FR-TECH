import { TestBed } from '@angular/core/testing';
import { provideI18nTesting } from '@fr-tech/shared/util-i18n/testing';

import { SkipLink } from './skip-link';

describe('SkipLink', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideI18nTesting()] });
  });

  it('moves the focus into <main>, not only the scroll position', async () => {
    const main = document.createElement('main');
    main.id = 'main';
    main.tabIndex = -1;
    document.body.append(main);
    const fixture = TestBed.createComponent(SkipLink);
    await fixture.whenStable();

    const link = fixture.nativeElement.querySelector('a');
    expect(link.textContent?.trim()).toBe('Przejdź do treści');
    const click = new MouseEvent('click', { bubbles: true, cancelable: true });
    link.dispatchEvent(click);

    expect(document.activeElement).toBe(main);
    expect(click.defaultPrevented).toBe(true);
    main.remove();
  });

  it('does nothing when the page has no <main> yet', async () => {
    const fixture = TestBed.createComponent(SkipLink);
    await fixture.whenStable();
    const link = fixture.nativeElement.querySelector('a');
    const click = new MouseEvent('click', { bubbles: true, cancelable: true });
    link.dispatchEvent(click);
    expect(click.defaultPrevented).toBe(false);
  });
});
