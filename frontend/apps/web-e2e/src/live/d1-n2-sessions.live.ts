import { expect, type Page, test } from '@playwright/test';
import fs from 'node:fs';
import path from 'node:path';
import { signInContext } from './support/accounts';
import { EVIDENCE } from './support/env';
import { pickupFiles, readMail, waitForMail } from './support/mail';
import { newVisitor } from './support/page';
import { poolTwoFactor } from './support/pool';

/**
 * D1 N2, second proof (live, real API, no route mocks): two trusted browser sessions are signed in; session A files the
 * request, session B (already signed in) sees it, and a further sign-in with the second step (session C) cancels it on the
 * server. Also records which mails the owner gets (no dedicated mail exists for the automatic cancellation).
 */
test('D1 N2: second session sees the request; a later 2FA sign-in cancels it', async ({
  browser,
}) => {
  test.setTimeout(600_000);
  const account = await poolTwoFactor('disSessions', 'dis-n2s');
  const shots = path.join(EVIDENCE, 'd1-n2');
  fs.mkdirSync(shots, { recursive: true });
  const steps: string[] = [];
  const note = (s: string) => {
    steps.push(s);
  };
  const shot = async (page: Page, name: string) => {
    await page
      .locator('#splash')
      .waitFor({ state: 'detached' })
      .catch(() => undefined);
    await page.screenshot({ path: path.join(shots, name), fullPage: true });
  };

  const ctxA = await newVisitor(browser, 'pl', 'light');
  const pageA = await ctxA.newPage();
  await signInContext(ctxA, account);
  const ctxB = await newVisitor(browser, 'pl', 'light');
  const pageB = await ctxB.newPage();
  await signInContext(ctxB, account);
  note(
    '1. Dwie osobne zaufane sesje (A i B), każda zalogowana hasłem i kodem z aplikacji.',
  );

  await pageB.goto('/app/dashboard');
  await expect(pageB.getByTestId('two-factor-banner')).toBeHidden();
  note('2. Sesja B przed prośbą: brak banera.');

  const before = pickupFiles();
  const link = await ctxA.request.post(
    '/Identity/TwoFactor/DisableRequest/Link',
    { data: { email: account.email } },
  );
  expect(link.status()).toBe(204);
  const mail = await waitForMail(before, account.email, 'disable-two-factor');
  await pageA.goto(mail.link as string);
  await expect(pageA.getByTestId('disable-trusted')).toBeVisible();
  await pageA.getByLabel('Hasło', { exact: true }).fill(account.password);
  await pageA
    .getByRole('button', { name: 'Poproś o wyłączenie weryfikacji' })
    .click();
  await expect(pageA.getByTestId('disable-deadline')).toBeVisible();
  await shot(pageA, '6-sesja-A-prosba.png');
  note('3. Sesja A: link z maila + hasło → „Prośba przyjęta” (a8w).');

  await pageB.reload();
  await expect(pageB.getByTestId('two-factor-banner')).toContainText(
    'Trwa prośba o wyłączenie',
  );
  await shot(pageB, '7-sesja-B-widzi-prosbe.png');
  note(
    '4. Sesja B (już zalogowana) po wczytaniu widzi baner d8: stan z serwera.',
  );

  const mailsBeforeCancel = pickupFiles();
  const ctxC = await newVisitor(browser, 'pl', 'light');
  await ctxC.newPage();
  await signInContext(ctxC, account);
  note(
    '5. Sesja C: kolejne logowanie hasłem i kodem z aplikacji (drugi składnik).',
  );

  await pageB.reload();
  await expect(pageB.getByTestId('two-factor-banner')).toBeHidden();
  await shot(pageB, '8-sesja-B-po-logowaniu-C.png');
  await pageB.goto('/app/settings/security');
  await expect(pageB.getByTestId('disable-pending')).toBeHidden();
  await shot(pageB, '9-sesja-B-ustawienia.png');
  note(
    '6. Sesja B po przeładowaniu: baner i prośba zniknęły (anulowane po stronie serwera przez logowanie C).',
  );

  const body = (await pageB.locator('main').innerText()).replace(/\s+/g, ' ');
  note(
    `7. Ustawienia po anulowaniu, fragment: „${body.slice(0, 220)}”. 2FA nadal włączone: sesja C weszła kodem, a 2FA można tylko wyłączyć przez prośbę.`,
  );

  const pageA2 = await ctxA.newPage();
  await pageA2.goto(mail.link as string);
  await expect(pageA2.getByRole('heading', { level: 1 })).toHaveText(
    'Prośba anulowana',
  );
  await shot(pageA2, '10-link-po-anulowaniu-a8c.png');
  note(
    `8. Ten sam link z maila po anulowaniu: „${(await pageA2.getByRole('heading', { level: 1 }).textContent())?.trim()}” (a8c).`,
  );

  const newMails = pickupFiles()
    .filter((f) => !mailsBeforeCancel.includes(f))
    .map(readMail)
    .filter((m) => m.to.toLowerCase() === account.email.toLowerCase());
  note(
    `9. Nowe wiadomości dla właściciela od logowania C: ${newMails.length ? newMails.map((m) => `«${m.subject}»`).join('; ') : 'brak (automatyczne anulowanie nie kolejkuje maila; plan W2/N1 go nie wymaga)'}.`,
  );
  fs.writeFileSync(
    path.join(shots, 'steps-sessions.json'),
    JSON.stringify({ result: 'PASS', steps }, null, 1),
  );
  await ctxA.close();
  await ctxB.close();
  await ctxC.close();
});
