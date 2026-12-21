import { cva, type VariantProps } from 'class-variance-authority';

export const switchVariants = cva('relative inline-flex shrink-0 cursor-pointer items-center rounded-full border border-transparent transition-all focus-visible:border-ring focus-visible:ring-ring/50 aria-invalid:border-destructive aria-invalid:ring-destructive/20 dark:aria-invalid:border-destructive/50 dark:aria-invalid:ring-destructive/40 data-[state=checked]:bg-primary data-[state=unchecked]:bg-input dark:data-[state=unchecked]:bg-input/80 after:absolute after:-inset-x-3 after:-inset-y-[15px] focus-visible:ring-[3px] disabled:cursor-not-allowed aria-invalid:ring-[3px] peer outline-none disabled:opacity-50', {
  variants: {
    zSize: {
      // Whole pixels, 2 px between the track edge and the thumb on every side (1 px border + 1 px padding).
      default: 'h-5 w-9 p-px',
      sm: 'h-4 w-7 p-px',
    },
  },
  defaultVariants: {
    zSize: 'default',
  },
});

/**
 * The thumb sits at the start of the track (a margin, not a transform: the layout snaps to device pixels,
 * so the gaps stay equal on every zoom). Checked: it moves by the free width of the track (track - 4 px - thumb).
 */
export const switchThumbVariants = cva(
  'pointer-events-none block shrink-0 rounded-full bg-background ring-0 transition-[margin] motion-reduce:transition-none dark:data-[state=checked]:bg-primary-foreground dark:data-[state=unchecked]:bg-foreground',
  {
    variants: {
      zSize: {
        default: 'size-4 data-[state=checked]:ms-4',
        sm: 'size-3 data-[state=checked]:ms-3',
      },
    },
    defaultVariants: {
      zSize: 'default',
    },
  },
);

export type ZardSwitchSizeVariants = NonNullable<VariantProps<typeof switchVariants>['zSize']>;
