import { PHOTO_DROP_LIMITS } from '@fr-tech/photo-drop/data-access';

/** Characters the clouds refuse in a folder name (backend `ChooseFolderRequestValidator`). */
const FOLDER_FORBIDDEN = /[/\\:*?"<>|]/;

/** A name for a new folder: 1–80 characters, no path separators or characters the clouds refuse. */
export function isValidFolderName(name: string): boolean {
  return (
    name.length > 0 &&
    name.length <= PHOTO_DROP_LIMITS.name &&
    !FOLDER_FORBIDDEN.test(name)
  );
}
