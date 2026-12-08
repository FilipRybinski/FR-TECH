import { Component, signal } from '@angular/core';
import type { Meta, StoryObj } from '@storybook/angular-vite';
import { ZardButtonComponent } from '@zard/components/button';
import { ZardDialogImports } from '@zard/components/dialog';

@Component({
  selector: 'app-story-dialog',
  imports: [ZardButtonComponent, ZardDialogImports],
  template: `
    <button z-button type="button" (click)="visible.set(true)">
      Otwórz dialog
    </button>
    <z-dialog [(zVisible)]="visible">
      <z-dialog-header>
        <z-dialog-title>Wylogować urządzenie?</z-dialog-title>
        <z-dialog-description
          >Sesja na tym urządzeniu zostanie zakończona.</z-dialog-description
        >
      </z-dialog-header>
      <z-dialog-footer>
        <button z-button zType="outline" type="button" z-dialog-close>
          Anuluj
        </button>
        <button z-button type="button" z-dialog-close>Wyloguj</button>
      </z-dialog-footer>
    </z-dialog>
  `,
})
class DialogExample {
  protected readonly visible = signal(false);
}

const meta: Meta<DialogExample> = {
  title: 'Dialogi/Potwierdzenie',
  component: DialogExample,
};

export default meta;
export const Confirmation: StoryObj<DialogExample> = {};
