/** Text of the input or textarea that fired the event ('' for anything else). */
export function eventValue(event: Event): string {
  const target = event.target;
  return target instanceof HTMLInputElement ||
    target instanceof HTMLTextAreaElement
    ? target.value
    : '';
}
