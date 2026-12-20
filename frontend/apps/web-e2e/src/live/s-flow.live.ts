import { expect, test } from '@playwright/test';
import fs from 'node:fs';
import path from 'node:path';
import { signInContext } from './support/accounts';
import { EVIDENCE } from './support/env';
import { pickupFiles, readMail } from './support/mail';
import { newVisitor } from './support/page';
import { poolPlain } from './support/pool';

/**
 * S flow (live, no mocks): Google link started from the security settings (password proof, Google stand-in chooser) leaves
 * exactly one D4 notice ("Google połączone") in mail-pickup.
 */
test('S: linking Google from settings sends exactly one D4 mail', async ({
  browser,
}) => {
  test.setTimeout(240_000);
  const account = await poolPlain(
    'googleOne',
    'google-one',
    'm1-google-one@example.test',
  );
  const shots = path.join(EVIDENCE, 's-flow');
  fs.mkdirSync(shots, { recursive: true });
  const log: string[] = [];
  const context = await newVisitor(browser, 'pl', 'light');
  const page = await context.newPage();
  await signInContext(context, account);
  const before = pickupFiles();

  await page.goto('/app/settings/security');
  await page.getByTestId('google-connect').click();
  const dialog = page.getByRole('dialog');
  await dialog.getByLabel('Obecne hasło').fill(account.password);
  await page.screenshot({ path: path.join(shots, '1-potwierdzenie.png') });
  await dialog.getByRole('button', { name: 'Potwierdź' }).click();
  log.push('1. Ustawienia → „Połącz” → potwierdzenie hasłem.');

  await page.waitForURL(/localhost:8090|google-test/);
  await page.screenshot({ path: path.join(shots, '2-wybor-konta.png') });
  await page.getByRole('link', { name: account.email }).click();
  log.push('2. Zastępnik Google: wybór konta ' + account.email + '.');

  await page.waitForLoadState('networkidle');
  await page
    .locator('#splash')
    .waitFor({ state: 'detached' })
    .catch(() => undefined);
  log.push(
    '3. Po powrocie: ' +
      page.url().replace(/[?#].*/, '') +
      ' — „' +
      (await page
        .getByRole('heading', { level: 1 })
        .first()
        .textContent()
        .catch(() => '')) +
      '”',
  );
  await page.screenshot({ path: path.join(shots, '3-po-powrocie.png') });
  const confirm = page.getByTestId('google-link-confirm');
  if (await confirm.isVisible().catch(() => false)) {
    await confirm.click();
    log.push('4. „Połącz” potwierdzone.');
  }
  await page.waitForTimeout(8000);
  await page.screenshot({ path: path.join(shots, '4-wynik.png') });
  const mails = pickupFiles()
    .filter((f) => !before.includes(f))
    .map(readMail)
    .filter((m) => m.to.toLowerCase() === account.email.toLowerCase());
  log.push(
    '5. Nowe wiadomości dla konta: ' +
      mails.map((m) => `${m.file} «${m.subject}»`).join('; '),
  );
  fs.writeFileSync(
    path.join(shots, 'log.json'),
    JSON.stringify(
      { log, mails: mails.map((m) => ({ file: m.file, subject: m.subject })) },
      null,
      1,
    ),
  );
  expect(mails.length).toBe(1);
});
