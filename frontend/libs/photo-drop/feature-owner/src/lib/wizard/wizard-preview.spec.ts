import { TestBed } from '@angular/core/testing';
import { provideI18nTesting } from '@fr-tech/shared/util-i18n/testing';

import photoDropPl from '../../i18n/pl.json';
import { WizardPreview } from './wizard-preview';

describe('WizardPreview', () => {
  it('joins the date and the organizer and shows the greeting', async () => {
    TestBed.configureTestingModule({
      providers: [provideI18nTesting({ photoDrop: photoDropPl })],
    });
    const fixture = TestBed.createComponent(WizardPreview);
    fixture.componentRef.setInput('name', 'Wesele');
    fixture.componentRef.setInput('date', '12 czerwca 2027');
    fixture.componentRef.setInput('organizer', 'Ania i Tomek');
    fixture.componentRef.setInput('greeting', 'Dziękujemy!');
    for (let i = 0; i < 3; i++) {
      await fixture.whenStable();
      fixture.detectChanges();
    }
    const el: HTMLElement = fixture.nativeElement;
    expect(el.textContent).toContain('12 czerwca 2027 · Ania i Tomek');
    expect(el.textContent).toContain('Wesele');
    expect(el.textContent).toContain('Dziękujemy!');
  });
});
