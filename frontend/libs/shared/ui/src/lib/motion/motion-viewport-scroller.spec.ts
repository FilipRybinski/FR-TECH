import { animate } from 'motion';
vi.mock('motion', () => ({ animate: vi.fn(() => ({ stop: vi.fn() })) }));
import { ViewportScroller } from '@angular/common';
import { TestBed } from '@angular/core/testing';

import { provideMotion } from './motion-config';
import { mockReducedMotion } from './match-media.mock';
import { MotionViewportScroller } from './motion-viewport-scroller';

describe('MotionViewportScroller', () => {
  let section: HTMLElement;

  beforeEach(() => {
    mockReducedMotion(false);
    TestBed.configureTestingModule({ providers: [provideMotion()] });
    section = document.createElement('section');
    section.id = 'modules';
    section.style.scrollMarginTop = '16px';
    document.body.append(section);
  });

  afterEach(() => {
    section.remove();
    vi.unstubAllGlobals();
    vi.restoreAllMocks();
  });

  it('replaces the router scroller', () => {
    expect(TestBed.inject(ViewportScroller)).toBeInstanceOf(
      MotionViewportScroller,
    );
  });

  it('loads Motion and scrolls to an anchor with a tween, keeping scroll-margin-top', async () => {
    const to = vi.mocked(animate).mockClear();
    TestBed.inject(ViewportScroller).scrollToAnchor('modules');

    await vi.waitFor(() =>
      expect(to).toHaveBeenCalledWith(
        0,
        -16,
        expect.objectContaining({ onUpdate: expect.any(Function) }),
      ),
    );
  });

  it('jumps without animation when the user prefers reduced motion', () => {
    mockReducedMotion(true);
    const to = vi.mocked(animate).mockClear();
    const scrollTo = vi.spyOn(window, 'scrollTo').mockReturnValue(undefined);
    TestBed.inject(ViewportScroller).scrollToAnchor('modules');

    expect(to).not.toHaveBeenCalled();
    expect(scrollTo).toHaveBeenCalledWith({ left: 0, top: -16 });
  });

  it('ignores an unknown anchor', () => {
    const to = vi.mocked(animate).mockClear();
    TestBed.inject(ViewportScroller).scrollToAnchor('missing');
    expect(to).not.toHaveBeenCalled();
  });
});
