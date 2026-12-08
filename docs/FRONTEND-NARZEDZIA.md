# Narzędzia frontendu MyApp

Punktem odniesienia są Angular 22.3, Nx 24.1 i Vitest 4.1 z [manifestu frontendu](../frontend/package.json) oraz `@angular/build:application` z [konfiguracji web](../frontend/apps/web/project.json).

## Testy i dokumentacja

- **fast-check w Vitest.** Uzupełnia testy przykładów o generowanie danych i redukcję kontrprzykładu. Nadaje się do sprawdzania własności, takich jak odwracalność konwersji lub idempotencja normalizacji. `fc.assert(fc.property(...))` działa w zwykłym teście Vitest. Adapter `@fast-check/vitest` daje `test.prop`. Manifest upstream deklaruje Vitest 4.1 i 5. Przy wyborze adaptera sprawdź zakres w wydanej wersji paczki. [Poradnik fast-check 4](https://v4.fast-check.dev/docs/tutorials/quick-start/) · [Manifest adaptera](https://github.com/dubzzz/fast-check/blob/main/packages/vitest/package.json)
- **Compodoc.** Generuje statyczną dokumentację Angulara, z obsługą Angulara 22 i komponentów standalone. W Nx można wskazać osobny `tsconfig.docs.json` obejmujący aplikację i biblioteki oraz wykluczający testy. Do uruchomienia lokalnego pasuje Node 24, który mieści się w testowanym przez Compodoc zakresie. [Wsparcie Angulara](https://compodoc.app/guides/getting-started.html) · [Instalacja i konfiguracja](https://compodoc.app/guides/installation.html)

## Daty i numery telefonów

- **date-fns.** Przydaje się tam, gdzie logika potrzebuje obliczeń kalendarzowych, przedziałów lub parsowania. Dobieraj funkcje do semantyki danych, szczególnie gdy liczy się dzień lokalny albo przejście czasu letniego. Wersja 4 obsługuje jawny kontekst strefy za pomocą `@date-fns/tz`; sam import funkcji z `date-fns` korzysta z kontekstu przekazanej daty. [date-fns](https://github.com/date-fns/date-fns) · [Strefy czasowe](https://github.com/date-fns/date-fns/blob/main/pkgs/core/docs/timeZones.md)
- **libphonenumber-js.** Warto wprowadzić przy wymaganiu parsowania i formatowania numerów międzynarodowych. Biblioteka obsługuje format E.164 i rozróżnia kontrolę możliwej długości od walidacji cyfr. Wariant metadanych `min` pokrywa podstawowe parsowanie i formatowanie, a `max` zapewnia dokładniejsze reguły walidacji oraz rozpoznawanie typów numerów. [Dokumentacja libphonenumber-js](https://github.com/catamphetamine/libphonenumber-js/blob/master/README.md)

## Pomiary wydajności

- **Analizator esbuild.** Kompilacja `npx nx build web --configuration=production --stats-json` przekazuje opcję do buildera Angulara. Plik statystyk przeglądarki można otworzyć w analizatorze esbuild, aby zobaczyć wkład modułów do poszczególnych fragmentów aplikacji. `source-map-explorer` analizuje pliki JavaScript z mapami źródłowymi i przydaje się, gdy potrzebne jest przypisanie bajtów do źródeł na podstawie map. [Angular CLI](https://angular.dev/cli/build#application-builder-options) · [Analizator esbuild](https://esbuild.github.io/analyze/) · [source-map-explorer](https://github.com/danvk/source-map-explorer)
- **web-vitals.** Standardowy moduł udostępnia LCP, INP i CLS. Diagnostyka ładuje moduł na żądanie i rejestruje metryki raz na dokument. INP wymaga interakcji. Część wartości może pojawić się dopiero po ukryciu karty. Wynik jednej sesji służy do diagnostyki; ocena Core Web Vitals opiera się na 75. percentylu pomiarów użytkowników z osobnym podziałem na urządzenia mobilne i komputery. [API web-vitals](https://github.com/GoogleChrome/web-vitals#usage) · [Core Web Vitals](https://web.dev/articles/vitals)

## Użycie w repozytorium

Polecenia uruchamiaj w `frontend/`.

| Cel               | Polecenie i wynik                                                                                                                                                                                                                                                  |
| ----------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| Testy własności   | `npx nx test photo-drop-util-upload` uruchamia przykłady i `test.prop` z `@fast-check/vitest`. Podczas odtwarzania błędu użyj `seed` i `path` z wyniku fast-check.                                                                                                 |
| Dokumentacja kodu | `npm run docs` generuje `dist/compodoc/index.html` z aplikacji i bibliotek.                                                                                                                                                                                        |
| Skład bundla      | `npm run perf:bundle` buduje wariant produkcyjny i generuje `dist/apps/web/bundle.html`. Do odczytu tekstowego uruchom `npm run perf:stats`, a potem `node .claude/skills/performance/bundle-report.mjs [pakiet]`.                                                 |
| Kontrakty API     | `npm run api:spec` i `npm run api:generate` tworzą typy i schematy Zod Mini z OpenAPI backendu w `libs/shared/util-api-contracts`. Mocki e2e są typowane kontraktami, a `npm run check` sprawdza też typy `web-e2e`. Zasady: [KONTRAKTY-API.md](KONTRAKTY-API.md). |
| Web Vitals        | Otwórz stronę z `?web-vitals` i sprawdź komunikaty `[web-vitals]` w konsoli. Kliknij element na stronie i przełącz kartę, aby odczytać metryki zgłaszane po interakcji lub ukryciu. Diagnostyka zapisuje wartości wyłącznie w konsoli i niczego nie wysyła.        |

Frontend używa `startOfToday()` do ograniczeń w lokalnych polach daty i `addHours()` do blokad trwających 24, 168 lub 720 godzin. Blokada ma stały czas trwania podczas zmiany czasu. Prezentację dat w szablonach obsługuje Angular DatePipe. Obecne formularze nie przyjmują numerów telefonu. Wprowadzenie takiego pola jest warunkiem dodania libphonenumber-js.

`npm run check` obejmuje testy własności przez istniejący target Vitest. Przy zmianach konfiguracji dokumentacji uruchom `npm run docs`. Przy zmianie rozmiaru bundla lub wydajności porównaj pomiary produkcyjne przed i po zmianie. Raporty zapisują się w ignorowanym katalogu `dist/`.

## Kolejne kroki

Lighthouse usunięty z projektu (decyzja użytkownika, 2026-12-08).

## Dostępność, integracje i katalog komponentów

- `npm run test:a11y` uruchamia axe w Playwright na stronie logowania, w dialogu konfiguracji 2FA i w trzech stanach publicznej zbiórki zdjęć, na komputerze i telefonie. Wyniki JSON są załącznikami testów. Scenariusze biegną również w pełnym zestawie e2e. [Dokumentacja Playwright](https://playwright.dev/docs/accessibility-testing)
- Test integracyjny `AccountApi` używa MSW w Node do przechwytywania rzeczywistych żądań klienta HTTP. Zresetuj handlery po każdym teście i zgłaszaj żądania bez handlera. Playwright zachowuje własne przechwytywanie żądań. [Integracja MSW](https://mswjs.io/guides/integrations/node)
- `npm run storybook` uruchamia katalog na porcie 6006. `npm run storybook:build` zapisuje statyczną wersję w `dist/storybook/`. Pierwsze historie pokazują pole daty w PL/EN, dialog i listę podczas ładowania. Przełącznik na pasku zmienia motyw. [Storybook dla Angulara z Vite](https://storybook.js.org/docs/get-started/frameworks/angular-vite)
- Pełny audyt frontendu (polecenia po kolei i testy ręczne) opisuje skill `frontend-audit`.
