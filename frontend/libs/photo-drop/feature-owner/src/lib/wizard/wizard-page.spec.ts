import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { PhotoDropApi } from '@fr-tech/photo-drop/data-access';
import { SnackbarStore } from '@fr-tech/shared/state';
import { provideI18nTesting } from '@fr-tech/shared/util-i18n/testing';
import { provideTanStackQuery, QueryClient } from '@tanstack/angular-query';

import photoDropPl from '../../i18n/pl.json';
import { WizardPage } from './wizard-page';

describe('WizardPage', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        provideTanStackQuery(() => new QueryClient()),
        provideI18nTesting({ photoDrop: photoDropPl }),
        { provide: PhotoDropApi, useValue: {} },
        { provide: SnackbarStore, useValue: {} },
      ],
    });
  });

  it('marks the empty name and moves the focus to it', async () => {
    const fixture = TestBed.createComponent(WizardPage);
    document.body.appendChild(fixture.nativeElement);
    for (let i = 0; i < 3; i++) {
      await fixture.whenStable();
      fixture.detectChanges();
    }
    const el: HTMLElement = fixture.nativeElement;
    expect(el.querySelector('h1')?.textContent.trim()).toBe('Nowa zbiórka');
    expect(el.querySelector('[aria-current="step"]')?.textContent).toContain(
      'Wydarzenie',
    );
    const next = Array.from(el.querySelectorAll('button')).find(
      (b) => b.textContent.trim() === 'Dalej: podłącz dysk',
    );
    next?.click();
    await new Promise((resolve) => setTimeout(resolve));
    for (let i = 0; i < 2; i++) {
      await fixture.whenStable();
      fixture.detectChanges();
    }
    const name = el.querySelector('#pd-name');
    expect(name?.getAttribute('aria-invalid')).toBe('true');
    expect(name?.getAttribute('aria-describedby')).toBe('pd-name-error');
    expect(el.querySelector('#pd-name-error')?.textContent).toContain(
      'Wpisz nazwę zbiórki.',
    );
    expect(document.activeElement).toBe(name);
    fixture.nativeElement.remove();
  });
});
