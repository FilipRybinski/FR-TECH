/*
 * @fr-tech/shared/ui/date-time: date (and time) field built from zard/ui.
 * A separate entry point on purpose: the calendar and its popover belong only
 * in the lazy chunks of the forms that use them, not in the initial bundle
 * the main @fr-tech/shared/ui barrel ends up in.
 */
export { DateTimeField } from './lib/date-time-field/date-time-field';
