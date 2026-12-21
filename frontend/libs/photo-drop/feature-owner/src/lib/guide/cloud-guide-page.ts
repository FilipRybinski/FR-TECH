import { Component, computed, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';
import { APP_PATHS } from '@fr-tech/shared/util-models';

import { PhotoDropBack } from '../shared/photo-drop-back';

const EVENT_ID = /^[\da-f]{8}-(?:[\da-f]{4}-){3}[\da-f]{12}$/i;

@Component({
  selector: 'app-photo-drop-guide',
  imports: [PhotoDropBack, RouterLink, TranslocoDirective],
  templateUrl: './cloud-guide-page.html',
  host: { class: 'flex flex-col gap-6' },
})
export class CloudGuidePage {
  protected readonly steps = [1, 2, 3, 4, 5, 6];
  protected readonly problems = [1, 2, 3];
  protected readonly base = APP_PATHS.photoDrop;
  readonly embedded = input(false);
  readonly guideEvent = input<string | undefined>();
  protected readonly parentEvent = computed(() => {
    const id = this.guideEvent();
    return id && EVENT_ID.test(id) ? id : null;
  });
}
