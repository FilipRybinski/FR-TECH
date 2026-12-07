import * as z from 'zod/mini';

import {
  emptyEventForm,
  type EventFormModel,
  eventFormSchema,
} from '../event-form/event-form-model';

const KEY = 'fr-photo-drop-draft';

const draftSchema = z.object({
  model: eventFormSchema,
  pendingId: z.nullable(z.string()),
  /** Cover as a data URL (best effort: lost when too big for the storage). */
  cover: z.nullable(z.string()),
});

export interface WizardDraft {
  model: EventFormModel;
  pendingId: string | null;
  cover: string | null;
}

/**
 * The wizard keeps its state in the component; only across the OAuth
 * redirect (step 2) it lives in sessionStorage of this tab.
 */
export function readDraft(): WizardDraft | null {
  try {
    const raw = sessionStorage.getItem(KEY);
    const parsed = raw ? draftSchema.safeParse(JSON.parse(raw)) : null;
    if (!parsed?.success) return null;
    return {
      ...parsed.data,
      model: { ...emptyEventForm(), ...parsed.data.model },
    };
  } catch {
    return null;
  }
}

export function writeDraft(draft: WizardDraft): void {
  try {
    sessionStorage.setItem(KEY, JSON.stringify(draft));
  } catch {
    try {
      sessionStorage.setItem(KEY, JSON.stringify({ ...draft, cover: null }));
    } catch {
      // Storage full or blocked: the user fills step 1 again.
    }
  }
}

export function clearDraft(): void {
  try {
    sessionStorage.removeItem(KEY);
  } catch {
    // ignore
  }
}

export function fileToDataUrl(file: File): Promise<string> {
  return new Promise((resolve, reject) => {
    const reader = new FileReader();
    reader.onload = () =>
      typeof reader.result === 'string'
        ? resolve(reader.result)
        : reject(new Error('read'));
    reader.onerror = () => reject(reader.error);
    reader.readAsDataURL(file);
  });
}

export async function dataUrlToFile(url: string): Promise<File | null> {
  try {
    const blob = await (await fetch(url)).blob();
    return new File([blob], 'cover', { type: blob.type });
  } catch {
    return null;
  }
}
