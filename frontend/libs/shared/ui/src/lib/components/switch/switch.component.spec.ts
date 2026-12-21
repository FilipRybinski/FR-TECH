import { TestBed } from '@angular/core/testing';

import { ZardSwitchComponent } from './switch.component';

describe('ZardSwitchComponent', () => {
  async function render(checked: boolean, size?: 'default' | 'sm') {
    const fixture = TestBed.createComponent(ZardSwitchComponent);
    fixture.componentRef.setInput('zChecked', checked);
    if (size) fixture.componentRef.setInput('zSize', size);
    await fixture.whenStable();
    const el: HTMLElement = fixture.nativeElement;
    const track = el.querySelector<HTMLElement>('[role="switch"]');
    const thumb = track?.firstElementChild;
    if (!track || !(thumb instanceof HTMLElement)) throw new Error('no switch');
    return { fixture, track, thumb };
  }

  it('track and thumb use whole pixels with an equal 2 px gap on every side', async () => {
    const { track, thumb } = await render(false);
    // 36 x 20 track, 1 px border + 1 px padding, 16 px thumb centred by the flex row.
    expect(track.className).toContain('h-5');
    expect(track.className).toContain('w-9');
    expect(track.className).toContain('p-px');
    expect(thumb.className).toContain('size-4');
    expect(thumb.className).not.toContain('translate');
  });

  it('moves the thumb by the free width of the track when on (margin, no transform)', async () => {
    const off = await render(false);
    const on = await render(true);
    expect(off.thumb.getAttribute('data-state')).toBe('unchecked');
    expect(on.thumb.getAttribute('data-state')).toBe('checked');
    expect(on.thumb.className).toContain('data-[state=checked]:ms-4');
    expect(on.track.getAttribute('aria-checked')).toBe('true');
  });

  it('the small size keeps the same gap: 28 x 16 track, 12 px thumb, 12 px travel', async () => {
    const { track, thumb } = await render(true, 'sm');
    expect(track.className).toContain('h-4');
    expect(track.className).toContain('w-7');
    expect(thumb.className).toContain('size-3');
    expect(thumb.className).toContain('data-[state=checked]:ms-3');
  });
});
