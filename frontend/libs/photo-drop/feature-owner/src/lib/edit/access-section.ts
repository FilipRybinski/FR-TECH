import {
  Component,
  computed,
  inject,
  input,
  model,
  output,
} from '@angular/core';
import { type FieldTree, FormField } from '@angular/forms/signals';
import { TranslocoDirective, TranslocoService } from '@jsverse/transloco';
import { PinCells } from '@fr-tech/photo-drop/ui';
import { SnackbarStore } from '@fr-tech/shared/state';
import { ZardButtonComponent } from '@zard/components/button';

import type { EventFormModel } from '../event-form/event-form-model';
import {
  CHOICE,
  CHOICE_OFF,
  CHOICE_ON,
  FIELD_LABEL,
  HINT,
} from '../shared/styles';
import type { PinMode } from './edit-diff';

interface PinChoice {
  mode: PinMode;
  key: string;
}

const WITH_PIN: readonly PinChoice[] = [
  { mode: 'keep', key: 'keep' },
  { mode: 'set', key: 'set' },
  { mode: 'off', key: 'off' },
];
const WITHOUT_PIN: readonly PinChoice[] = [
  { mode: 'none', key: 'none' },
  { mode: 'require', key: 'require' },
];

/** "Dostęp" of the edit page: PIN (keep, set new, turn off), the guest link and a new link. */
@Component({
  selector: 'app-access-section',
  imports: [FormField, PinCells, TranslocoDirective, ZardButtonComponent],
  template: `
    <ng-container *transloco="let t">
      <div class="flex flex-col gap-5">
        <fieldset class="m-0 flex flex-col gap-2.5 border-0 p-0">
          <legend [class]="label" class="mb-2.5 p-0">
            {{ t('photoDrop.edit.access.pinTitle') }}
          </legend>
          <div
            role="radiogroup"
            class="grid gap-2 @[520px]:grid-cols-3"
            [attr.aria-label]="t('photoDrop.edit.access.pinTitle')"
          >
            @for (choice of choices(); track choice.mode) {
              @let on = mode() === choice.mode;
              <button
                type="button"
                role="radio"
                [class]="choiceBase"
                [class]="on ? choiceOn : choiceOff"
                [attr.aria-checked]="on"
                [attr.aria-describedby]="'pd-pin-' + choice.key + '-text'"
                [disabled]="disabled()"
                (click)="mode.set(choice.mode)"
              >
                <span class="text-sm font-semibold">{{
                  t('photoDrop.edit.access.' + choice.key)
                }}</span>
                <span
                  [id]="'pd-pin-' + choice.key + '-text'"
                  class="text-xs text-muted-foreground"
                  >{{ t('photoDrop.edit.access.' + choice.key + 'Text') }}</span
                >
              </button>
            }
          </div>
          @if (mode() === 'set' || mode() === 'require') {
            <div class="flex max-w-[330px] flex-col gap-1.5">
              <label for="pd-pin" [class]="label">{{
                t(
                  mode() === 'set'
                    ? 'photoDrop.edit.access.newPinLabel'
                    : 'photoDrop.edit.access.pinLabel'
                )
              }}</label>
              <app-pin-cells
                inputId="pd-pin"
                autocomplete="off"
                [formField]="f().pin"
                [errored]="pinMissing()"
                [describedBy]="
                  pinMissing() || f().pin().invalid() ? 'pd-pin-error' : null
                "
              />
              @if (pinMissing() || f().pin().invalid()) {
                <span id="pd-pin-error" class="text-sm text-destructive">{{
                  t('photoDrop.wizard.rules.pinInvalid')
                }}</span>
              }
            </div>
          }
          @switch (mode()) {
            @case ('set') {
              <p
                role="note"
                class="m-0 rounded-xl border border-border bg-muted p-3 text-sm"
              >
                <strong class="block">{{
                  t('photoDrop.edit.access.setWarnTitle')
                }}</strong>
                {{ t('photoDrop.edit.access.setWarn') }}
              </p>
            }
            @case ('off') {
              <p
                role="note"
                class="m-0 rounded-xl border border-border bg-muted p-3 text-sm"
              >
                <strong class="block">{{
                  t('photoDrop.edit.access.offWarnTitle')
                }}</strong>
                {{ t('photoDrop.edit.access.offWarn') }}
              </p>
            }
            @case ('require') {
              <p [class]="hint">{{ t('photoDrop.edit.access.requireNote') }}</p>
            }
          }
        </fieldset>

        <div class="flex flex-col gap-1.5 border-t border-border pt-4">
          <label for="pd-guest-link" [class]="label">{{
            t('photoDrop.edit.access.link')
          }}</label>
          <div class="flex flex-wrap items-center gap-2">
            <input
              id="pd-guest-link"
              readonly
              class="h-11 min-w-0 flex-1 rounded-lg border border-input bg-muted px-3 text-sm"
              [value]="guestUrl()"
            />
            <button
              z-button
              zType="outline"
              type="button"
              class="min-h-11"
              (click)="copy()"
            >
              {{ t('photoDrop.edit.access.copy') }}
            </button>
          </div>
          <span [class]="hint">{{
            t('photoDrop.edit.access.rotateNote')
          }}</span>
          <div>
            <button
              z-button
              zType="outline"
              type="button"
              class="min-h-11"
              [zDisabled]="disabled()"
              (click)="rotate.emit()"
            >
              {{ t('photoDrop.edit.access.rotate') }}
            </button>
          </div>
        </div>
      </div>
    </ng-container>
  `,
  host: { class: 'block' },
})
export class AccessSection {
  private readonly snackbar = inject(SnackbarStore);
  private readonly transloco = inject(TranslocoService);

  readonly form = input.required<FieldTree<EventFormModel>>();
  readonly hasPin = input(false);
  readonly guestUrl = input.required<string>();
  readonly disabled = input(false);
  readonly pinMissing = input(false);
  readonly mode = model.required<PinMode>();
  readonly rotate = output();

  protected readonly f = computed(() => this.form());
  protected readonly choices = computed(() =>
    this.hasPin() ? WITH_PIN : WITHOUT_PIN,
  );
  protected readonly label = FIELD_LABEL;
  protected readonly hint = HINT;
  protected readonly choiceBase = CHOICE;
  protected readonly choiceOn = CHOICE_ON;
  protected readonly choiceOff = CHOICE_OFF;

  protected async copy(): Promise<void> {
    try {
      await navigator.clipboard.writeText(this.guestUrl());
      this.snackbar.success(
        this.transloco.translate('photoDrop.edit.access.copied'),
      );
    } catch {
      // The field is selectable; copying by hand still works.
    }
  }
}
