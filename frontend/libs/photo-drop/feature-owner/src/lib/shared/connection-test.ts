import { inject, Service, signal } from '@angular/core';
import { TranslocoService } from '@jsverse/transloco';
import {
  CloudUpload,
  PhotoDropApi,
  type TestTarget,
} from '@fr-tech/photo-drop/data-access';
import type { TestStepView } from '@fr-tech/photo-drop/ui';
import type {
  TestResultDto,
  TestStartDto,
  TestStepDto,
} from '@fr-tech/shared/util-api-contracts/photodrop/types';

/** Keys of the 7 steps, in the order of the backend (§ 4.7). */
const STEP_KEYS = [
  'auth',
  'folder',
  'serverWrite',
  'browserUpload',
  'verify',
  'cleanup',
  'quota',
];

function testFile(size: number): Blob {
  const bytes = new Uint8Array(size);
  crypto.getRandomValues(bytes.subarray(0, Math.min(size, 65536)));
  return new Blob([bytes], { type: 'image/jpeg' });
}

/**
 * Runs the mandatory connection test (§ 4.7): server steps, then the upload
 * from this browser exactly as a guest would, then `complete`. Used by the
 * wizard (pending connection) and the event details (existing storage).
 */
@Service({ autoProvided: false })
export class ConnectionTestRunner {
  private readonly api = inject(PhotoDropApi);
  private readonly cloud = inject(CloudUpload);
  private readonly transloco = inject(TranslocoService);

  readonly running = signal(false);
  readonly result = signal<TestResultDto | null>(null);
  readonly steps = signal<readonly TestStepView[]>([]);

  reset(result: TestResultDto | null = null): void {
    this.result.set(result);
    this.steps.set(result ? this.view(result.steps, null) : []);
  }

  /** Runs the test; errors of the API are thrown to the page. */
  async run(target: TestTarget): Promise<TestResultDto> {
    this.running.set(true);
    this.result.set(null);
    this.steps.set(this.view([], 'auth'));
    try {
      const start = await this.api.startTest(target);
      if (start.result) {
        this.finish(start.result);
        return start.result;
      }
      this.steps.set(this.view(start.steps, 'browserUpload'));
      const began = performance.now();
      const browserOk = await this.browserStep(start);
      const result = await this.api.completeTest(
        target,
        start.testId,
        browserOk,
        Math.round(performance.now() - began),
      );
      this.finish(result);
      return result;
    } finally {
      this.running.set(false);
    }
  }

  private async browserStep(start: TestStartDto): Promise<boolean> {
    const upload = start.browserUpload;
    if (!upload) return false;
    const file = testFile(upload.size);
    if (upload.mode === 'proxy' && upload.proxyPath) {
      try {
        await this.api.testChunk(upload.proxyPath, file);
        return true;
      } catch {
        return false;
      }
    }
    if (!upload.uploadUrl) return false;
    const answer = await this.cloud.put(
      upload.uploadUrl,
      upload.headers,
      file,
      0,
      upload.size,
    );
    return answer.status >= 200 && answer.status < 300;
  }

  private finish(result: TestResultDto): void {
    this.result.set(result);
    this.steps.set(this.view(result.steps, null));
  }

  private view(
    done: readonly TestStepDto[],
    running: string | null,
  ): TestStepView[] {
    const byKey = new Map(done.map((s) => [s.key, s]));
    return STEP_KEYS.map((key) => {
      const title = this.transloco.translate(`photoDrop.wizard.steps7.${key}`);
      const step = byKey.get(key);
      return step
        ? {
            key,
            title,
            status: step.status,
            message: step.message,
            durationMs: step.durationMs,
          }
        : {
            key,
            title,
            status: key === running ? 'running' : 'pending',
            message: '',
            durationMs: null,
          };
    });
  }
}
