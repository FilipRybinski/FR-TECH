import type { Meta, StoryObj } from '@storybook/angular-vite';
import { SkeletonList } from '@fr-tech/shared/ui';

const meta: Meta<SkeletonList> = {
  title: 'Wczytywanie/Lista',
  component: SkeletonList,
};

export default meta;
type Story = StoryObj<SkeletonList>;
export const Notifications: Story = {
  args: { rows: 4, avatar: true, trailing: true },
};
export const Sessions: Story = { args: { rows: 3 } };
