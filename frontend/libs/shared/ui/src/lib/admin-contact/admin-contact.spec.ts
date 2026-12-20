import { TestBed } from '@angular/core/testing';

import { AdminContact } from './admin-contact';

async function mount(email: string | null): Promise<HTMLElement> {
  const fixture = TestBed.createComponent(AdminContact);
  fixture.componentRef.setInput('email', email);
  fixture.componentRef.setInput('label', 'Napisz do administratora');
  fixture.componentRef.setInput('fallback', 'Skontaktuj się');
  await fixture.whenStable();
  const el: HTMLElement = fixture.nativeElement;
  return el;
}

describe('AdminContact', () => {
  it('links to the configured address', async () => {
    const el = await mount('help@example.test');
    const link = el.querySelector('a');
    expect(link?.getAttribute('href')).toBe('mailto:help@example.test');
    expect(link?.textContent).toContain('Napisz do administratora');
    expect(el.querySelector('p')).toBeNull();
  });

  it.each([null, '', '  '])(
    'hides the link and shows the note for %j',
    async (email) => {
      const el = await mount(email);
      expect(el.querySelector('a')).toBeNull();
      expect(el.querySelector('p')?.textContent).toContain('Skontaktuj się');
    },
  );
});
