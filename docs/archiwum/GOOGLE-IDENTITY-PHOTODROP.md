# Google Drive i logowanie Google

## Zmiany w aplikacji

- PhotoDrop obsługuje wyłącznie Google Drive. Kod pozostałych integracji, ich ustawienia i wpisy w interfejsie usunięto. Ewentualne stare rekordy innych dostawców są odczytywane jako niedostępne i nie inicjują połączenia. W kreatorze jest ogólna informacja o przyszłych dostawcach.
- Identity udostępnia `GET /Identity/Google/Available`, `Start` oraz `Callback`. OAuth korzysta ze stanu, PKCE i zabezpieczonego ciasteczka. Callback pobiera zweryfikowany profil Google, a Identity używa istniejącego `SessionService` z JWT i refresh cookie.
- Nowe konto powstaje po akceptacji regulaminu. Użytkownik istniejącego konta sam łączy Google w Preferencjach po zalogowaniu; konto Google może mieć **inny adres e-mail** niż konto FR-TECH (decyzja 2026-12-07: zalogowany użytkownik potwierdza oba konta). Powiązanie przechowuje identyfikator Google `sub` w unikatowej, opcjonalnej kolumnie `Identities.GoogleSubject`. Nie ma automatycznego łączenia kont po zgodnym e-mailu.
- Zgoda jest wymagana przy **każdym** logowaniu przez Google (nie trzeba zgadywać, kiedy jest potrzebna): kliknięcie bez niej nie przechodzi do Google i pokazuje błąd pod polem „Zaznacz zgodę, aby zalogować się przez Google.” (`aria-invalid`, fokus na polu). Backend dalej używa jej tylko przy zakładaniu konta.
- Konto z powiązanym Google (także założone przez Google) ma w sesji `googleLinked: true`; Preferencje pokazują wtedy „Konto Google jest połączone. Możesz logować się przez Google.” zamiast przycisku łączenia. Odłączania Google na razie nie ma.
- Przyciski „Zaloguj się przez Google” (logowanie, pełna szerokość, zgoda nad przyciskiem) i „Połącz konto Google” (Preferencje, `z-button` outline) mają logo Google z `apps/web/public/icons/google.svg` (zasób z kolorami marki, nie tokeny motywu).
- Konfiguracja logowania w `GoogleLoginConfiguration` jest osobna od `PhotoDropConfiguration.providers.google`. Sekrety i klucze wprowadza operator. Instrukcja wdrożenia znajduje się w [docs/KONFIGURACJA-CHMUR.md](../../docs/KONFIGURACJA-CHMUR.md).

## Próba z rzeczywistym kontem

Po uzupełnieniu konfiguracji sprawdź nową rejestrację, powiązanie istniejącego konta, ponowne logowanie i odmowę zgody. Oddzielnie utwórz zbiórkę Google Drive i prześlij plik z linku gościa. Do prób potrzebne są poświadczenia obu klientów OAuth.

## Nawigacja Zbiórki zdjęć

Widoczne przyciski powrotu kierują do listy zbiórek lub szczegółów wydarzenia. Instrukcja Dysku Google otwiera się w miejscu podczas tworzenia i ponownego łączenia, dzięki czemu zachowany jest stan formularza i testu połączenia. Instrukcja otwarta ze szczegółów umożliwia powrót do tej samej zbiórki.

## Błąd logowania Google na localhost — zdiagnozowany i poprawiony (2026-12-07)

Stos działa pod `http://localhost:8080`; OAuth w kontenerach Identity i PhotoDrop jest od 2026-12-07 na stałe w `deploy/local/config/{identity,photodrop}/appsettings.json` (wcześniej skrypt `Uruchom-Google-Local.ps1` z override'em w `%TEMP%`, który znikał przy każdym `docker compose up`). Szczegóły: `URUCHOMIENIE-LOKALNE.md`, „Logowanie Google i Dysk Google”.

**Diagnoza z logów Identity (6 prób, 13:03–13:11).** Stan OAuth, ciasteczko `__Host-myapp-google`, wymiana kodu (`/token` 200) i profil (`/userinfo` 200) działały za każdym razem. Błąd był w decyzji `GoogleAccountSignIn`:
- 5 prób logowania: brak konta z tym `GoogleSubject` i brak zapytania po e-mailu, czyli `acceptTerms=false`, więc konto nie mogło powstać. Zgoda była niezaznaczona; we wdrożonym obrazie checkbox stał **pod** przyciskiem. Test checkboxa (`login-form.spec.ts`) potwierdza, że po zaznaczeniu link ma `?acceptTerms=true`.
- 1 próba łączenia w Preferencjach: odrzucona przez warunek `existing.Email == email`. Lokalne konta są w domenach `admin.pl`/`test.pl`/`local.pl`, a konto Google ma inny adres, więc połączenie było niemożliwe.

**Poprawki.**
- Identity: łączenie bez wymogu identycznego e-maila (`GoogleAccountSignIn.cs`), test `A_signed_in_user_can_link_a_google_account_with_a_different_email`.
- Frontend: zgoda nad przyciskiem, komunikaty PL/EN bez „z tym samym adresem”, przyciski z logo Google.
- Sprawdzone: `dotnet test` 309/309; `auth-feature-auth` 40 i `dashboard-feature-shell` 21 testów, lint, typecheck i format zielone. Obrazy `identity` i `web` przebudowane i odtworzone z tym samym override, więc OAuth został; PhotoDrop nieruszany. Na żywo: `/login` 200, `Available` = true, `Start` → 302 do `accounts.google.com` z callbackiem `http://localhost:8080/Identity/Google/Callback` i ciasteczkiem, logo 200 i widoczne na `/login`, brak `fail`/`crit` w logach.

**Do sprawdzenia przez użytkownika** (prawdziwe konto Google): (1) zalogowany hasłem → Preferencje → „Połącz konto Google” → `?google=linked`, potem Preferencje pokazują „połączone” zamiast przycisku, wylogowanie i „Zaloguj się przez Google” (ze zgodą) na to samo konto; (2) inne konto Google: zaznaczyć zgodę → nowe konto i `/app`; (3) odmowa na ekranie Google → `/login?google=failed`; (4) zbiórka na Dysku Google i wysyłka z linku gościa.

W diagnostyce wypisuj wyłącznie statusy i nazwy etapów, bez sekretów, kodów, ciasteczek i tokenów.
