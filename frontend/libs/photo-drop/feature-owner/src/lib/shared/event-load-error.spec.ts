import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { provideI18nTesting } from '@fr-tech/shared/util-i18n/testing';

import photoDropPl from '../../i18n/pl.json';
import { EventLoadError, isAccessDenied } from './event-load-error';

describe('EventLoadError', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        provideI18nTesting({ photoDrop: photoDropPl }),
      ],
    });
  });

  function render(error: unknown) {
    const fixture = TestBed.createComponent(EventLoadError);
    fixture.componentRef.setInput('error', error);
    fixture.detectChanges();
    const el: HTMLElement = fixture.nativeElement;
    return { fixture, el };
  }

  it('tells the owner they have no access for 403 and 404, with a way back', () => {
    for (const status of [403, 404]) {
      const { el } = render(new HttpErrorResponse({ status }));
      expect(el.querySelector('h1')?.textContent.trim()).toBe(
        'Nie masz dostępu do tego widoku',
      );
      expect(el.textContent).toContain('Wróć do listy dostępnych wydarzeń.');
      expect(el.querySelector('a')?.textContent.trim()).toBe(
        'Wszystkie wydarzenia',
      );
      expect(el.querySelector('button')).toBeNull();
    }
  });

  it('offers a retry for other failures', () => {
    const { fixture, el } = render(new HttpErrorResponse({ status: 500 }));
    expect(isAccessDenied(new HttpErrorResponse({ status: 500 }))).toBe(false);
    expect(el.querySelector('h1')).toBeNull();
    const retried = vi.fn();
    fixture.componentInstance.retry.subscribe(retried);
    el.querySelector('button')?.click();
    expect(retried).toHaveBeenCalled();
  });
});
