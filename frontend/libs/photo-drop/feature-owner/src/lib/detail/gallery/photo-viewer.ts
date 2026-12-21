import { ZardButtonComponent } from '@zard/components/button';
import {
  afterNextRender,
  Component,
  computed,
  effect,
  type ElementRef,
  inject,
  Injector,
  input,
  output,
  signal,
  untracked,
  viewChild,
} from '@angular/core';
import { TranslocoDirective } from '@jsverse/transloco';

import type { GalleryPhoto } from './gallery-photo';

const ZOOMS: readonly number[] = [1, 1.5, 2];
/** Swipe: far enough and clearly more horizontal than vertical (as in the mockup). */
const SWIPE_MIN = 55;
const SWIPE_RATIO = 1.3;

/**
 * Viewer of one photo in a native modal `<dialog>`: previous/next, zoom 100/150/200 %,
 * keys (arrows, + and -, Esc), swipe at 100 %. The image is the preview, the thumbnail
 * is the fallback; a video shows the thumbnail and a link to the cloud.
 * The name of the file is only ever text.
 */
@Component({
  selector: 'app-photo-viewer',
  imports: [ZardButtonComponent, TranslocoDirective],
  templateUrl: './photo-viewer.html',
  host: { '(document:keydown)': 'onKey($event)' },
})
export class PhotoViewer {
  private readonly injector = inject(Injector);

  readonly photo = input.required<GalleryPhoto>();
  /** 1-based position of the photo and the number of all photos. */
  readonly position = input.required<number>();
  readonly total = input.required<number>();
  readonly hasPrev = input.required<boolean>();
  readonly hasNext = input.required<boolean>();
  /** The next page is loading: "Dalej" waits. */
  readonly busy = input(false);
  readonly previewSrc = input.required<string>();
  readonly thumbnailSrc = input.required<string>();

  readonly closed = output();
  readonly previous = output();
  readonly next = output();

  protected readonly zoom = signal(1);
  protected readonly zooms = ZOOMS;
  protected readonly failedId = signal<string | null>(null);
  protected readonly src = computed(() =>
    this.photo().isVideo || this.failedId() === this.photo().id
      ? this.thumbnailSrc()
      : this.previewSrc(),
  );
  protected readonly canNext = computed(() => this.hasNext() && !this.busy());
  protected readonly canZoomOut = computed(() => this.zoom() > ZOOMS[0]);
  protected readonly canZoomIn = computed(
    () => this.zoom() < ZOOMS[ZOOMS.length - 1],
  );
  protected readonly percent = computed(() => Math.round(this.zoom() * 100));

  private readonly photoId = computed(() => this.photo().id);
  private readonly dialog = viewChild<ElementRef<HTMLDialogElement>>('dialog');
  private readonly stage = viewChild<ElementRef<HTMLElement>>('stage');
  private swipeStart: { x: number; y: number } | null = null;

  constructor() {
    effect(() => {
      const el = this.dialog()?.nativeElement;
      if (el && !el.open) el.showModal();
    });
    // A new photo always starts at 100 %.
    effect(() => {
      this.photoId();
      untracked(() => this.zoom.set(1));
    });
    // A button that has just become disabled (the end of the list, the zoom limit)
    // must not keep the focus: it moves to the stage.
    effect(() => {
      this.canNext();
      this.hasPrev();
      this.canZoomIn();
      this.canZoomOut();
      untracked(() =>
        afterNextRender(
          () => {
            const active = document.activeElement;
            if (active instanceof HTMLButtonElement && active.disabled)
              this.stage()?.nativeElement.focus();
          },
          { injector: this.injector },
        ),
      );
    });
  }

  protected goPrevious(): void {
    if (this.hasPrev()) this.previous.emit();
  }

  protected goNext(): void {
    if (this.canNext()) this.next.emit();
  }

  protected step(direction: 1 | -1): void {
    const index = ZOOMS.indexOf(this.zoom()) + direction;
    if (index >= 0 && index < ZOOMS.length) this.zoom.set(ZOOMS[index]);
  }

  protected onKey(event: KeyboardEvent): void {
    if (event.ctrlKey || event.metaKey || event.altKey) return;
    switch (event.key) {
      case 'ArrowLeft':
        this.goPrevious();
        break;
      case 'ArrowRight':
        this.goNext();
        break;
      case '+':
      case '=':
        this.step(1);
        break;
      case '-':
        this.step(-1);
        break;
      default:
        return;
    }
    event.preventDefault();
  }

  protected onPointerDown(event: PointerEvent): void {
    this.swipeStart =
      event.pointerType === 'touch' && this.zoom() === 1
        ? { x: event.clientX, y: event.clientY }
        : null;
  }

  protected onPointerUp(event: PointerEvent): void {
    const start = this.swipeStart;
    this.swipeStart = null;
    if (!start || this.zoom() !== 1) return;
    const dx = event.clientX - start.x;
    const dy = event.clientY - start.y;
    if (Math.abs(dx) > SWIPE_MIN && Math.abs(dx) > SWIPE_RATIO * Math.abs(dy)) {
      if (dx < 0) this.goNext();
      else this.goPrevious();
    }
  }

  protected onImageError(): void {
    this.failedId.set(this.photo().id);
  }
}
