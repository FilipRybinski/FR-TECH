# Ustawienia konta i skalowanie tekstu

Specyfikacja z 2026-12-08: decyzje, kontrakt, ekrany. Makiety: `docs/design/ustawienia-konta/index.html` (otwórz w przeglądarce, przełączniki u góry: ekran, motyw, szerokość). Folder `frontend/.fr-tech-design/` nadpisuje kanwa, więc makiety są tutaj; projektant przenosi je na kanwę (HANDOFF „Uwagi do designu”).

## 1. Cel i zakres

Użytkownik sam zarządza kontem: dane, hasło, 2FA, połączenie z Google, sesje, dezaktywacja i usunięcie. Preferencje (wygląd) zostają osobno i dostają skalowanie tekstu.

- **Zębatka** (makieta `GearPanel`): nagłówek z avatarem, **„Preferencje”** („Motyw, język, rozmiar tekstu”) → `/app/preferences`, **„Ustawienia konta”** („Dane, hasło, bezpieczeństwo, sesje”) → `/app/settings`, **„Wyloguj”**.
- **Preferencje** (`/app/preferences`): Wygląd, **Rozmiar tekstu (nowe)**, Język, Powiadomienia. Karta „Konto Google” znika stąd i przechodzi do Ustawień.
- **Ustawienia konta** (`/app/settings`), trzy zakładki (trasy potomne, `routerLink`, na mobile przewijany pasek zakładek):
  - **Profil** `/app/settings/profile`: dane osobowe, adres e-mail;
  - **Bezpieczeństwo** `/app/settings/security`: hasło, weryfikacja dwuetapowa, konto Google, aktywne sesje;
  - **Konto** `/app/settings/account`: dezaktywacja, usunięcie (strefa niebezpieczna).
- Nie robimy: zmiany zdjęcia profilowego, kluczy dostępu (passkeys), 2FA przez SMS/e-mail, eksportu danych, logów aktywności, geolokalizacji IP.

## 2. Decyzje (D-U1 … D-U10)

- **D-U1 Konto bez hasła (założone przez Google).** Badanie: Atlassian i podobne serwisy każą kontu z logowaniem społecznościowym ustawić hasło **linkiem wysłanym na e-mail** (support.atlassian.com, „Log in with a third-party account”: „Can't log in?” → link na e-mail). OWASP/ASVS 2.1.5: zmiana hasła wymaga obecnego hasła; bez niego przejęta sesja mogłaby przejąć konto. Stąd:
  - Konto ma `HasPassword` (`IdentityDto.hasPassword`). Konto założone przez Google ma `false`; ustawienie hasła resetem lub linkiem zmienia na `true`. Migracja: konta z `GoogleSubject` → `false`, pozostałe → `true`. Dziś nie da się odróżnić konta założonego przez Google od konta z hasłem, które później połączono z Google. Pomyłka jest jednak bezpieczna: taki użytkownik zobaczy „Wyślij link do ustawienia hasła”, a jego dotychczasowe hasło dalej działa przy logowaniu (`HasPassword` steruje tylko interfejsem i akcjami wymagającymi hasła). Logowanie hasłem z poprawnym hasłem ustawia `HasPassword = true`.
  - `hasPassword = true`: karta „Hasło” → „Zmień hasło” (obecne, nowe, powtórz).
  - `hasPassword = false`: karta „Hasło” mówi „Logujesz się przez Google. Ustaw hasło, aby logować się też e-mailem.” → **„Wyślij link do ustawienia hasła”** → mail z linkiem do istniejącego `/reset-password?token=…` (ten sam token i strona co „Nie pamiętasz hasła?”, 60 min, jednorazowy, inny temat i treść maila).
  - Akcje wymagające hasła (zmiana e-maila, 2FA, odłączenie Google) dla konta bez hasła są wyłączone z podpowiedzią „Najpierw ustaw hasło”. Dezaktywacja i usunięcie konta bez hasła: potwierdzenie linkiem z e-maila (D-U8).
- **D-U2 Dane osobowe.** Edytowalne: imię, nazwisko (te same reguły co rejestracja: wymagane, ≤ 50 znaków, bez znaków sterujących; reguła `PersonName` wspólna z rejestracją). Bez hasła. Zapis przyciskiem „Zapisz zmiany” (formularz, nie autozapis), snackbar „Zapisano zmiany”.
- **D-U3 Zmiana e-maila.** Nowy adres + obecne hasło → link potwierdzający na **nowy** adres (24 h), na stary mail „Prośba o zmianę adresu” z informacją, co robić, jeśli to nie Ty. Do potwierdzenia konto ma stary adres; karta pokazuje „Czeka na potwierdzenie: nowy@…” z „Wyślij ponownie” i „Anuluj”. Po potwierdzeniu (`/confirm-email-change?token=…`, bez logowania): adres zmieniony, wszystkie sesje wylogowane, mail „Adres e-mail zmieniony” na stary adres. Zajęty adres: `EMAIL_TAKEN` przy potwierdzeniu i przy prośbie (enumeracja jak w rejestracji, HANDOFF „Otwarte”). Połączenie z Google zostaje (Google łączy po `sub`, nie po e-mailu).
- **D-U4 Zmiana hasła.** Obecne + nowe (8–128, cyfra, jak rejestracja) + powtórz (frontend). Po zmianie: pozostałe sesje wylogowane (bieżąca zostaje), mail „Hasło zostało zmienione”. Złe obecne hasło: `INVALID_PASSWORD`, liczone do limitu prób logowania (5 w 15 min → blokada 5 min, `TOO_MANY_ATTEMPTS`). Nowe = obecne: `PASSWORD_UNCHANGED`. Reset hasła z maila też wylogowuje wszystkie sesje (dziś nie robi, BACKEND-FR-TECH § 2.4 „opcjonalnie później”).
- **D-U5 Weryfikacja dwuetapowa (TOTP, RFC 6238).** Aplikacja: Google Authenticator lub dowolna zgodna (Microsoft Authenticator, 1Password…), 6 cyfr, 30 s, SHA-1, tolerancja ±1 krok, kod nie działa dwa razy.
  - Włączenie (kreator w oknie): 1) obecne hasło, 2) kod QR (`otpauth://totp/FR-TECH:{email}?secret=…&issuer=FR-TECH`, QR rysuje frontend biblioteką `qrcode`) + klucz do przepisania, 3) kod z aplikacji, 4) **10 kodów zapasowych** (pokazywane raz, „Pobierz .txt”, „Kopiuj”, potwierdzenie „Zapisałem kody”). Sekret szyfrowany (Data Protection), kody zapasowe jako hash, jednorazowe.
  - Logowanie hasłem z 2FA: `SignIn` nie ustawia ciasteczek, odpowiada `{ code: "TWO_FACTOR_REQUIRED", challenge }`; drugi ekran „Weryfikacja dwuetapowa” z polem na 6 cyfr i linkiem „Użyj kodu zapasowego”. Wyzwanie ważne 5 min, 5 prób; złe kody liczą się do limitu logowania. „Zapamiętaj mnie” z pierwszego kroku przechodzi dalej.
  - **Logowanie przez Google pomija 2FA** (zabezpiecza je Google); tak samo link „Ustaw hasło” i reset hasła nie pytają o kod.
  - Wyłączenie: hasło + kod (albo kod zapasowy). „Wygeneruj nowe kody zapasowe”: hasło, stare kody przestają działać. Mail przy włączeniu i wyłączeniu.
  - Administrator nie widzi sekretu; w panelu admina tylko znacznik „2FA” i akcja „Wyłącz 2FA” (gdy użytkownik stracił telefon i kody, po weryfikacji tożsamości poza aplikacją). Akcja admina w dzienniku audytu.
- **D-U6 Konto Google.** Karta „Konto Google”: niepołączone → „Połącz z Google” (istniejący przepływ `/Identity/Google/Start?link=true`); połączone → adres konta Google (nowe pole `googleEmail`) i **„Odłącz”** (obecne hasło; niedostępne bez hasła: „Ustaw hasło, zanim odłączysz Google – inaczej stracisz dostęp”). Wynik łączenia wraca na `/app/settings/security?google=linked|failed` (dziś `/app/preferences`).
- **D-U7 Aktywne sesje.** Sesja = jedno logowanie na jednym urządzeniu (rodzina refresh tokenów). Lista: przeglądarka i system (z `User-Agent`, parser po stronie backendu), typ urządzenia (komputer/telefon/tablet), sposób logowania (hasło/Google), adres IP częściowo zamaskowany (`83.24.•.•`), data logowania, ostatnia aktywność (odświeżenie tokenu, dokładność do minuty), znaczek **„To urządzenie”** na górze listy. Akcje: „Wyloguj” przy sesji (bez hasła, poza bieżącą), „Wyloguj wszystkie inne”. **Odwołanie sesji** unieważnia rodzinę refresh tokenów, zmienia `AccessStamp` i publikuje istniejący komunikat `UserAccessChanged` (RabbitMQ). Aktualne tokeny mają claim `session_id`. Pozostałe urządzenia mogą odnowić ważną sesję przez refresh. Wygasłe i odwołane sesje nie są pokazywane; wiersze sesji kasowane 30 dni po końcu.
- **D-U8 Dezaktywacja i usunięcie.**
  - **Dezaktywacja** (tymczasowa): konto wyłączone bez terminu: wszystkie sesje wylogowane, brak maili o powiadomieniach, wydarzenia Zbiórki zdjęć zamknięte dla gości (link gościa pokazuje „niedostępne”), w panelu admina status „Dezaktywowane”. **Zalogowanie przywraca konto**: po poprawnym logowaniu (hasło + 2FA albo Google) ekran „Twoje konto jest dezaktywowane” → „Aktywuj konto” / „Anuluj” (dopiero przycisk aktywuje i loguje).
  - **Usunięcie** (trwałe, z okresem na zmianę zdania): **30 dni** (ta sama retencja co usuwanie przez admina, D3), w tym czasie jak dezaktywacja; po 30 dniach istniejące zadanie `DeletedAccountsPurgeService` kasuje konto i publikuje usunięcie do pozostałych serwisów (Zbiórka zdjęć, powiadomienia, tokeny). Zalogowanie w tym czasie → ekran „Konto zostanie usunięte {data}” → „Przywróć konto” / „Anuluj”. Mail przy zaplanowaniu (z datą i informacją, jak przywrócić) i po trwałym usunięciu.
  - Potwierdzenie: hasło (konto z hasłem) albo link z e-maila (konto bez hasła, D-U1), plus przy usunięciu wpisanie słowa **USUŃ** (EN: **DELETE**). Ostatni aktywny administrator nie może się dezaktywować ani usunąć (`LAST_ADMINISTRATOR`, ta sama reguła co w panelu admina).
  - Usunięcie przez admina (D3) jest nieodwracalne dla użytkownika: logowanie go nie przywraca. Panel admina odróżnia „Usunięte przez użytkownika” od „Usunięte przez administratora”.
- **D-U9 Rozmiar tekstu.** `preferences.textScale`: `"sm" | "md" | "lg" | "xl"` = 90 / 100 / 112,5 / 125 % (`font-size` na `<html>`, cały układ w `rem`). Domyślnie `md`. Karta w Preferencjach: `radiogroup` z 4 kafelkami „Aa” w czterech rozmiarach (Mały, Standardowy, Duży, Bardzo duży) i podglądem zdania pod spodem; zapis jak reszta preferencji (optymistyczny, „Zapisano zmiany”). Gość: tylko `localStorage` (bez UI, wartość zostaje po wylogowaniu). Tylko w Preferencjach, nie w sidebarze.
- **D-U10 Maile** (Mailer, PL/EN wg preferencji, styl istniejących szablonów; projektant przenosi do `.fr-tech-design/emails`): `password-set-link`, `password-changed`, `email-change-confirm` (na nowy), `email-change-requested` (na stary), `email-changed` (na stary), `two-factor-enabled`, `two-factor-disabled`, `account-deactivated`, `account-deletion-scheduled`, `account-deleted`, `account-action-confirm` (link dla konta bez hasła). Każdy mail bezpieczeństwa ma zdanie „Jeśli to nie Ty, zresetuj hasło” z linkiem do `/forgot-password`.

## 3. Kontrakt (Identity, wszystko za Gateway `/Identity/...`, zalogowany, chyba że zaznaczono)

Format błędów jak w KONTRAKT.md (`{ code, reason }`, walidacja `VALIDATION_FAILED`). Nazwy w konwencji `POST /Identity/NazwaAkcji`.

| Metoda i ścieżka | Body | Odpowiedź | Błędy |
|---|---|---|---|
| `GET /Identity/Account` | — | `AccountDto { id, email, name, surname, hasPassword, pendingEmail?, twoFactorEnabled, recoveryCodesLeft, google: { linked, email? }, createdAt }` | 401 |
| `POST /Identity/UpdateProfile` | `{ name, surname }` | 200 `IdentityDto` | 400 |
| `POST /Identity/RequestEmailChange` | `{ newEmail, password }` | 204 | 400 `EMAIL_TAKEN`, `EMAIL_UNCHANGED`, `INVALID_PASSWORD`, `PASSWORD_REQUIRED`; 429 |
| `POST /Identity/ResendEmailChange` / `CancelEmailChange` | — | 204 | 400 `NO_PENDING_EMAIL_CHANGE`; 429 |
| `POST /Identity/ConfirmEmailChange` (bez logowania) | `{ token }` | 200 `{ email }` | 400 `InvalidAccountLink`, `EMAIL_TAKEN` |
| `POST /Identity/ChangePassword` | `{ currentPassword, newPassword }` | 204 | 400 `INVALID_PASSWORD`, `PASSWORD_UNCHANGED`, `PASSWORD_NEEDS_DIGIT`, `PASSWORD_REQUIRED`; 429 |
| `POST /Identity/SendSetPasswordLink` | — | 204 | 400 `PASSWORD_ALREADY_SET`; 429 (1/min) |
| `POST /Identity/TwoFactor/Setup` | `{ password }` | 200 `{ secret, otpauthUri }` | 400 `INVALID_PASSWORD`, `TWO_FACTOR_ALREADY_ENABLED`, `PASSWORD_REQUIRED` |
| `POST /Identity/TwoFactor/Enable` | `{ code }` | 200 `{ recoveryCodes: string[10] }` | 400 `INVALID_TWO_FACTOR_CODE`, `TWO_FACTOR_SETUP_EXPIRED` |
| `POST /Identity/TwoFactor/Disable` | `{ password, code }` (`code` = TOTP lub zapasowy) | 204 | 400 `INVALID_PASSWORD`, `INVALID_TWO_FACTOR_CODE` |
| `POST /Identity/TwoFactor/RecoveryCodes` | `{ password }` | 200 `{ recoveryCodes }` | 400 `INVALID_PASSWORD`, `TWO_FACTOR_NOT_ENABLED` |
| `POST /Identity/SignIn` (zmiana) | bez zmian | 200 `IdentityDto` **albo** 200 `{ code: "TWO_FACTOR_REQUIRED", challenge }` (bez ciasteczek) | jak dziś + `ACCOUNT_DEACTIVATED`/`ACCOUNT_PENDING_DELETION` (patrz niżej) |
| `POST /Identity/SignIn/TwoFactor` (bez logowania) | `{ challenge, code?, recoveryCode? }` | 200 `IdentityDto` (ciasteczka) | 400 `INVALID_TWO_FACTOR_CODE`, `TWO_FACTOR_CHALLENGE_EXPIRED`; 429 |
| `POST /Identity/Google/Unlink` | `{ password }` | 204 | 400 `INVALID_PASSWORD`, `PASSWORD_REQUIRED`, `GOOGLE_NOT_LINKED` |
| `GET /Identity/Sessions` | — | `SessionDto[] { id, current, browser, os, device: "desktop"\|"mobile"\|"tablet", method: "password"\|"google", ipMasked, createdAt, lastSeenAt }` | 401 |
| `DELETE /Identity/Sessions/{id}` | — | 204 | 404 `SESSION_NOT_FOUND`, 400 `CANNOT_REVOKE_CURRENT` |
| `POST /Identity/Sessions/RevokeOthers` | — | 200 `{ revoked }` | — |
| `POST /Identity/DeactivateAccount` | `{ password? }` | 204 (konto z hasłem: wylogowany) / 202 (bez hasła: wysłano link) | 400 `INVALID_PASSWORD`, `LAST_ADMINISTRATOR` |
| `POST /Identity/DeleteAccount` | `{ password?, confirmation: "USUŃ"\|"DELETE" }` | 204 `{ deletionAt }` / 202 (link) | 400 `INVALID_PASSWORD`, `CONFIRMATION_MISMATCH`, `LAST_ADMINISTRATOR` |
| `POST /Identity/ConfirmAccountAction` (bez logowania) | `{ token }` | 200 `{ action: "deactivate"\|"delete", deletionAt? }` | 400 `InvalidAccountLink` |
| `POST /Identity/ReactivateAccount` (bez logowania) | `{ reactivation }` | 200 `IdentityDto` (ciasteczka) | 400 `REACTIVATION_EXPIRED` |
| `POST /Identity/UpdatePreferences` (zmiana) | + `textScale?` | 200 pełne `preferences` z `textScale` | 400 |

- `SignIn` (hasło, po 2FA) i powrót z Google dla konta dezaktywowanego albo w okresie usuwania: 200 `{ code: "ACCOUNT_DEACTIVATED" | "ACCOUNT_PENDING_DELETION", reactivation, deletionAt? }` bez ciasteczek; Google wraca na `/login?reactivate={reactivation}`. `reactivation` ważne 5 min.
- `IdentityDto` dostaje `hasPassword` i `twoFactorEnabled`; `preferences` dostaje `textScale`.
- Limity w Gateway (na IP/min): `SignIn/TwoFactor` 20, `ChangePassword`, `RequestEmailChange`, `TwoFactor/*`, `Google/Unlink`, `DeactivateAccount`, `DeleteAccount` 10, `SendSetPasswordLink`, `ResendEmailChange` 5, `ConfirmEmailChange`, `ConfirmAccountAction`, `ReactivateAccount` 10.
- Nowe ustawienia (sekret `IDENTITY_SETTINGS`): `AccountLinksConfiguration.ConfirmEmailChangeUrl`, `ConfirmAccountActionUrl`; `TwoFactorConfiguration { Issuer: "FR-TECH", ChallengeLifetime: "00:05:00" }`; `SessionConfiguration { RetentionAfterEnd: "30.00:00:00" }`. `ActionTokens` dostaje cele `EmailChange` (24 h), `SetPassword` (60 min, ten sam co reset), `AccountAction` (60 min).

## 3a. Walidacja (frontend i backend, te same reguły)

Backend: FluentValidation, kody błędów jak w `backend-api`, komunikaty PL/EN w `.resx`. Frontend: walidatory formularzy (Angular Signal Forms / Reactive, jak w rejestracji), komunikat pod polem po opuszczeniu pola lub próbie wysłania, przycisk aktywny zawsze (błędy pokazuje próba wysłania), błąd z backendu mapowany na pole po `code` (klucze `settings.errors.*`). Frontend nigdy nie jest jedyną kontrolą.

| Pole | Reguła (obie strony) | Kod błędu backendu | Tylko frontend |
|---|---|---|---|
| imię, nazwisko | wymagane po `trim`, ≤ 50 (jak rejestracja), bez znaków sterujących | `NotEmpty`, `MaximumLength`, `INVALID_CHARACTERS` | przycisk „Zapisz” nieaktywny bez zmian |
| nowy e-mail | wymagany, format e-mail, ≤ 254, różny od obecnego (bez wielkości liter) | `INVALID_EMAIL`, `MaximumLength`, `EMAIL_UNCHANGED`, `EMAIL_TAKEN` | — |
| obecne hasło (każde okno) | wymagane, ≤ 1024 | `NotEmpty`, `INVALID_PASSWORD` | — |
| nowe hasło | 8–128, co najmniej jedna cyfra, różne od obecnego | `MinimumLength`, `MaximumLength`, `PASSWORD_NEEDS_DIGIT`, `PASSWORD_UNCHANGED` | wskaźnik spełnionych warunków |
| powtórz hasło | — | — | równe nowemu (`passwordsMismatch`) |
| kod 2FA | dokładnie 6 cyfr (spacje usuwane) | `INVALID_TWO_FACTOR_CODE` | pole `inputmode="numeric"`, `autocomplete="one-time-code"`, wysyłka po 6. cyfrze |
| kod zapasowy | format `xxxx-xxxx` (a–z, 0–9, myślnik opcjonalny, wielkość liter bez znaczenia) | `INVALID_TWO_FACTOR_CODE` | — |
| potwierdzenie usunięcia | dokładnie `USUŃ` (PL) / `DELETE` (EN), wielkość liter bez znaczenia | `CONFIRMATION_MISMATCH` | przycisk „Usuń konto” aktywny dopiero po poprawnym słowie |
| `textScale` | jedna z `sm`, `md`, `lg`, `xl` | `INVALID_TEXT_SCALE` | — |
| id sesji | GUID należący do użytkownika, nie bieżący | `SESSION_NOT_FOUND`, `CANNOT_REVOKE_CURRENT` | brak przycisku przy bieżącej |
| `challenge`, `reactivation`, tokeny z linków | wymagane, ≤ 512 | `TWO_FACTOR_CHALLENGE_EXPIRED`, `REACTIVATION_EXPIRED`, `InvalidAccountLink` | — |

- Reguły stanu konta (backend, kody 400): `PASSWORD_REQUIRED` (akcja wymaga hasła, konto go nie ma), `PASSWORD_ALREADY_SET`, `TWO_FACTOR_ALREADY_ENABLED`, `TWO_FACTOR_NOT_ENABLED`, `TWO_FACTOR_SETUP_EXPIRED` (kreator starszy niż 10 min), `GOOGLE_NOT_LINKED`, `NO_PENDING_EMAIL_CHANGE`, `LAST_ADMINISTRATOR`.
- Limity: złe hasło lub kod w każdym oknie liczy się do blokady logowania (5 w 15 min → `TOO_MANY_ATTEMPTS` + `retryAfterSeconds`); frontend pokazuje odliczanie jak na logowaniu (`cooldown.ts`).
- Testy: każda reguła ma test walidatora (backend) i test komponentu formularza (frontend).

## 4. Dane (Identity)

- `Identities`: `HasPassword bool`, `PasswordChangedAt?`, `PendingEmail?`, `TwoFactorSecret?` (zaszyfrowany), `TwoFactorEnabledAt?`, `DeactivatedAt?`, `GoogleEmail?`. Samodzielne usunięcie = `DeletedAt` + `DeletedById = Id`.
- Nowa tabela `TwoFactorRecoveryCodes (Id, UserId, CodeHash, UsedAt?)`.
- Nowa tabela `UserSessions (Id = FamilyId, UserId, Method, Browser, Os, Device, IpAddress, UserAgent ≤ 512, CreatedAt, LastSeenAt, EndsAt, RevokedAt?)`; `RefreshTokens.FamilyId` → FK.
- Istniejące rodziny refresh tokenów bez sesji: przy migracji tworzone wiersze z „Nieznana przeglądarka”.

## 5. Ekrany (makiety w `docs/design/ustawienia-konta/`)

| Makieta | Trasa / miejsce |
|---|---|
| Zębatka z „Ustawienia konta” | dropdown w panelu (desktop i mobile) |
| Preferencje + Rozmiar tekstu | `/app/preferences` |
| Ustawienia → Profil | `/app/settings/profile` (+ stan „czeka na potwierdzenie”) |
| Ustawienia → Bezpieczeństwo | `/app/settings/security` (konto z hasłem i konto Google bez hasła) |
| Okna: zmiana hasła, zmiana e-maila, kreator 2FA (4 kroki), wyłączenie 2FA, odłączenie Google, wylogowanie wszystkich | okna dialogowe (ZardUI dialog), na mobile pełny ekran od dołu |
| Ustawienia → Konto | `/app/settings/account`, okna dezaktywacji i usunięcia |
| Logowanie: drugi krok 2FA, kod zapasowy | `/login` (ten sam układ co logowanie) |
| Logowanie: konto dezaktywowane / w okresie usuwania | `/login` |
| Potwierdzenie zmiany e-maila, potwierdzenie akcji z linku | `/confirm-email-change`, `/confirm-account-action` (układ jak `ConfirmEmail*`) |

Teksty PL w makietach są ostateczne; EN tłumaczy frontend w `i18n`. Sidebar w `/app/settings/*` bez aktywnej pozycji (jak Preferencje). Nagłówek „Konto / Ustawienia”.

## 6. Kolejność wdrożenia

Backend przed frontendem (CLAUDE.md), w paczkach, każda zamknięta wpisem w HANDOFF:
1. Preferencja `textScale` + frontend (najmniejsza, niezależna).
2. Zębatka, szkielet `/app/settings`, Profil (imię, nazwisko), przeniesienie karty Google.
3. Hasło: `HasPassword`, zmiana, link „Ustaw hasło”, wylogowanie po resecie.
4. Sesje: `UserSessions`, `sid`, `SessionRevoked`, lista i wylogowanie.
5. 2FA: kreator, drugi krok logowania, kody zapasowe, akcja admina.
6. Zmiana e-maila.
7. Google: odłączanie, `googleEmail`.
8. Dezaktywacja i usunięcie, ekrany przy logowaniu, statusy w panelu admina.
9. Maile, limity w Gateway, dokumentacja (KONTRAKT, ARCHITEKTURA, regulamin: § o usuwaniu konta zamiast „na prośbę e-mailem”).
