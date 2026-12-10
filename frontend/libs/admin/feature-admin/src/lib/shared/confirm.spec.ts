import { TestBed } from '@angular/core/testing';
import { TranslocoService } from '@jsverse/transloco';
import { ZardAlertDialogService } from '@zard/components/alert-dialog';

import { AdminConfirm } from './confirm';

describe('AdminConfirm', () => {
  it('passes names typed by users to the dialog as text, not markup', () => {
    const confirm = vi.fn();
    TestBed.configureTestingModule({
      providers: [
        AdminConfirm,
        { provide: ZardAlertDialogService, useValue: { confirm } },
        {
          provide: TranslocoService,
          useValue: { translate: (key: string) => key },
        },
      ],
    });

    void TestBed.inject(AdminConfirm).ask({
      title: 'Zablokować?',
      text: 'Konto <img src="https://tracker.example/x.png"> „Anna & Co”',
      ok: 'Zablokuj',
    });

    // The dialog renders zDescription with [innerHTML]: no tag may survive.
    expect(confirm).toHaveBeenCalledWith(
      expect.objectContaining({
        zDescription:
          'Konto &lt;img src=&quot;https://tracker.example/x.png&quot;&gt; „Anna &amp; Co”',
      }),
    );
  });
});
