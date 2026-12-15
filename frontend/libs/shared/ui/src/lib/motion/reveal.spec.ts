import { prepareReveal } from './reveal';
it('restores existing styles on cancellation', () => {
  const item = document.createElement('span');
  item.style.opacity = '0.8';
  const reveal = prepareReveal([item]);
  reveal.play();
  reveal.cancel();
  expect(item.style.opacity).toBe('0.8');
  expect(item.style.visibility).toBe('');
});
it('shows a focused control immediately, even before scrolling', () => {
  const item = document.createElement('button');
  const reveal = prepareReveal([item]);
  item.dispatchEvent(new Event('focusin'));
  reveal.play();
  expect(item.style.opacity).toBe('');
});
