import type { Meta, StoryObj } from '@storybook/angular-vite';
import { DateTimeField } from '@fr-tech/shared/ui/date-time';

const meta: Meta<DateTimeField> = {
  title: 'Formularze/Data i godzina',
  component: DateTimeField,
  args: {
    withTime: true,
    value: '2026-12-08T14:30',
    locale: 'pl',
    timeLabel: 'Godzina',
    clearLabel: 'Wyczyść',
  },
};

export default meta;
type Story = StoryObj<DateTimeField>;
export const Polish: Story = {};
export const English: Story = {
  args: { locale: 'en', timeLabel: 'Time', clearLabel: 'Clear' },
};
export const Invalid: Story = { args: { invalid: true } };
