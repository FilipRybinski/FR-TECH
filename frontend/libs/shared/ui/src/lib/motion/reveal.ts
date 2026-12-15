import { animate } from 'motion';
import { MOTION } from './motion-settings';

export function prepareReveal(items: HTMLElement[]) {
  const animations = items.map((item, index) => {
    const { opacity, translate } = item.style;
    const restore = () => Object.assign(item.style, { opacity, translate });
    item.style.opacity = '0';
    let finished = false;
    let controls: { stop(): void } | undefined;
    function finish() {
      if (finished) return;
      finished = true;
      item.removeEventListener('focusin', finish);
      controls?.stop();
      restore();
    }
    item.addEventListener('focusin', finish);
    if (item.contains(item.ownerDocument.activeElement)) finish();
    return {
      play() {
        if (finished) return;
        controls = animate(0, 1, {
          duration: MOTION.duration,
          delay: index * MOTION.stagger,
          ease: MOTION.ease,
          onUpdate(progress) {
            if (finished) return;
            item.style.opacity = String(progress);
            item.style.translate =
              '0 ' + MOTION.enterOffset * (1 - progress) + 'px';
          },
          onComplete() {
            controls = undefined;
            finish();
          },
        });
      },
      cancel: finish,
    };
  });
  return {
    play: () => animations.forEach((a) => a.play()),
    cancel: () => animations.forEach((a) => a.cancel()),
  };
}
