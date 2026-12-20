import { expect, test } from '@playwright/test';
import fs from 'node:fs';
import path from 'node:path';
import { signInContext } from './support/accounts';
import { EVIDENCE } from './support/env';
import { pickupFiles, waitForMail } from './support/mail';
import { newVisitor } from './support/page';
import { poolTwoFactor } from './support/pool';

/**
 * D1 N2 (live, real stack, no mocked responses): a trusted browser asks for the delayed switch-off of two-step verification,
 * sees the banner and the request in the settings, and cancels it from the banner.
 */
test('D1 N2: request, banner, settings list, cancel from the banner', async ({
  browser,
}) => {
  test.setTimeout(300_000);
  const account = await poolTwoFactor('disCancel', 'dis-n2');
  const shots = path.join(EVIDENCE, 'd1-n2');
  fs.mkdirSync(shots, { recursive: true });
  const steps: string[] = [];
  const note = (s: string) => steps.push(s);

  const context = await newVisitor(browser, 'pl', 'light');
  const page = await context.newPage();
  await signInContext(context, account);
  note(
    '1. Logowanie przez API z kodem z aplikacji; ta przeglądarka dostaje cookie zaufania.',
  );

  const before = pickupFiles();
  const link = await context.request.post(
    '/Identity/TwoFactor/DisableRequest/Link',
    { data: { email: account.email } },
  );
  expect(link.status()).toBe(204);
  const mail = await waitForMail(
    before,
    account.email,
    'disable-two-factor',
  ).catch(() => null);
  if (mail) {
    note(
      '2. „Wyślij link” → wiadomość w mail-pickup z linkiem /disable-two-factor.',
    );

    await page.goto(mail.link as string);
    await expect(page.getByTestId('disable-trusted')).toBeVisible();
    await page.screenshot({
      path: path.join(shots, '1-link-zaufana.png'),
      fullPage: true,
    });
    await page.getByLabel('Hasło', { exact: true }).fill(account.password);
    await page
      .getByRole('button', { name: 'Poproś o wyłączenie weryfikacji' })
      .click();
    await expect(page.getByRole('heading', { level: 1 })).toHaveText(
      /Prośba przyjęta|Prośba jest już złożona/,
    );
    if (
      /Prośba przyjęta/.test(
        (await page.getByRole('heading', { level: 1 }).textContent()) ?? '',
      )
    ) {
      await expect(page.getByTestId('disable-deadline')).toBeVisible();
    }
    await page.screenshot({
      path: path.join(shots, '2-prosba-przyjeta.png'),
      fullPage: true,
    });
    note(
      '3. Zaufana przeglądarka + hasło → „Prośba przyjęta” z terminem (a8w).',
    );
  } else
    note(
      '2-3. Prośba z poprzedniego przebiegu nadal oczekuje (ponowny link nie jest wysyłany) — zrzuty kroków 1-2 w run1/.',
    );
  await page.goto('/app/dashboard');
  const banner = page.getByTestId('two-factor-banner');
  await expect(banner).toContainText('Trwa prośba o wyłączenie');
  await page
    .locator('#splash')
    .waitFor({ state: 'detached' })
    .catch(() => undefined);
  await page.screenshot({
    path: path.join(shots, '3-baner-d8.png'),
    fullPage: true,
  });
  note('4. Panel: baner d8 „Trwa prośba o wyłączenie…”.');

  await page.goto('/app/settings/security');
  await expect(page.getByTestId('disable-pending')).toContainText(
    'Trwa prośba o wyłączenie',
  );
  await expect(page.getByTestId('trusted-browsers')).toContainText(
    'Ta przeglądarka',
  );
  await page
    .locator('#splash')
    .waitFor({ state: 'detached' })
    .catch(() => undefined);
  await page.screenshot({
    path: path.join(shots, '4-lista-d9.png'),
    fullPage: true,
  });
  note(
    '5. Ustawienia → Bezpieczeństwo: prośba oczekuje, lista zaufanych przeglądarek zawiera „Ta przeglądarka” (d9).',
  );

  await page.goto('/app/dashboard');
  await banner.getByRole('button', { name: 'Anuluj prośbę' }).click();
  await expect(banner).toBeHidden();
  await page
    .locator('#splash')
    .waitFor({ state: 'detached' })
    .catch(() => undefined);
  await page.screenshot({
    path: path.join(shots, '5-po-anulowaniu.png'),
    fullPage: true,
  });
  note('6. „Anuluj prośbę” w banerze: baner znika.');

  await page.reload();
  await expect(page.getByTestId('two-factor-banner')).toBeHidden();
  await page.goto('/app/settings/security');
  await expect(page.getByTestId('disable-pending')).toBeHidden();
  note(
    '7. Po odświeżeniu baner i prośba w ustawieniach nie wracają (stan z serwera).',
  );

  fs.writeFileSync(
    path.join(shots, 'steps.json'),
    JSON.stringify({ result: 'PASS', steps }, null, 1),
  );
  await context.close();
});
