import { cva, type VariantProps } from 'class-variance-authority';

export const skeletonVariants = cva('bg-muted animate-pulse rounded-md motion-reduce:animate-none');
export type ZardSkeletonVariants = VariantProps<typeof skeletonVariants>;
