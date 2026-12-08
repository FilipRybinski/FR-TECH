# Kontrakty API: typy i schematy generowane z backendu

Frontend nie przepisuje ręcznie typów i schematów Zod odpowiedzi backendu. Generuje je z opisu OpenAPI, który backend tworzy ze swoich rekordów C#.

```
C# rekordy (X.Core/DTO, komendy i żądania)
  └─ npm run api:spec      → frontend/openapi/<serwis>.json
       └─ npm run api:generate → frontend/libs/shared/util-api-contracts/src/generated/<serwis>/{types,zod}.gen.ts
            └─ import type { AccountDto } from '@myapp/shared/util-api-contracts/identity/types'
               import { zAccountDto } from '@myapp/shared/util-api-contracts/identity/zod'
```

Polecenia uruchamiaj w `frontend/`. Żadne z nich nie ma listy serwisów: wszystko wynika z konfiguracji.

| Polecenie              | Co robi                                                                                                                                                                                                                                                                                                  |
| ---------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `npm run api:spec`     | `dotnet build ../MyApp.sln -p:OpenApiGenerateDocuments=true`. Dokument zapisuje każdy projekt `*.Api`, który w csproj ma `OpenApiDocumentsDirectory` (pakiet `Microsoft.Extensions.ApiDescription.Server`); nazwa pliku to nazwa projektu bez `.Api`, małymi literami. Nie potrzebuje bazy ani RabbitMQ. |
| `npm run api:generate` | `openapi-ts`: `openapi-ts.config.ts` bierze każdy `openapi/*.json` i zapisuje typy oraz schematy Zod Mini do `src/generated/<serwis>/`. Katalog jest czyszczony przy każdym przebiegu.                                                                                                                   |

Nowy serwis dla frontendu: w jego `X.Api.csproj` dodaj pakiet `Microsoft.Extensions.ApiDescription.Server` i ten sam `PropertyGroup` co w `Identity.Api.csproj` (`OpenApiGenerateDocuments`, `OpenApiDocumentsDirectory`, `OpenApiGenerateDocumentsOptions`). Nic więcej: `api:spec` i `api:generate` go znajdą, a ścieżka `@myapp/shared/util-api-contracts/<serwis>/types` zadziała od razu (wildcard w `tsconfig.base.json`).

## Reguły

- **Backend.** Po zmianie endpointu, rekordu odpowiedzi lub żądania uruchom `npm run api:spec && npm run api:generate` i dołącz zmienione `openapi/*.json` oraz `src/generated/` do tej samej zmiany. Wpis w HANDOFF „Zmiany kontraktu” zostaje: opisuje zmianę i kody błędów.
- **Nullowalność odpowiedzi.** Backend zawsze zapisuje każde pole, także `null`, więc w odpowiedzi każde pole jest wymagane. `string?` daje `string | null` (`z.nullable`), nie pole opcjonalne. Wyjątek: pole z `[JsonIgnore(Condition = WhenWritingNull)]` jest opcjonalne. Typ w C# jest kontraktem: `?` tylko tam, gdzie wartość naprawdę bywa pusta. Referencja `ActorDto? Actor` też jest nullable (`allOf` + `nullable`).
- **Nullowalność żądań.** Ciało żądania pisze klient, więc w schematach użytych jako body (także zagnieżdżonych) pole z `?` jest opcjonalne (`?: T | null`), a pole bez `?` wymagane (`OptionalNullableRequestMembersFilter`).
- **Stały zbiór wartości.** Pole `string` o kilku dozwolonych wartościach oznacz `[property: AllowedValues("light", "dark")]` (stałe zamiast literałów, gdy istnieją). W OpenAPI staje się `enum`, na frontendzie unią i `z.enum([...])`. JSON zostaje zwykłym stringiem. W rekordach żądań zbiór sprawdza reguła FluentValidation (ma kod błędu). `AllowedValues` uruchomiłby tam dodatkowo walidację modelu MVC.
- **Liczby.** `int` i `long` mają w opisie `integer` bez formatu (`z.int()`, `number`): rozmiary w bajtach mieszczą się w 2^53, a `int64` dawałby w Zodzie `bigint`.
- **Drugi kształt odpowiedzi i zdarzenia SignalR.** Typ, którego żadna akcja nie zwraca wprost (druga odpowiedź SignIn: `SignInStepDto`; ładunki zdarzeń huba), dodaj atrybutem `[OpenApiSchema(typeof(X))]` na akcji lub kontrolerze (`Shared.Infrastructure.Documentation`).
- **Frontend.** Odpowiedzi parsuj wygenerowanym schematem (`zAccountDto.parse(body)`), a typów używaj bezpośrednio (`AccountDto`, `AdminUserListItemDto['status']`). Nie kopiuj ich i nie twórz aliasów. Ręcznie zostaje tylko to, czego nie ma w OpenAPI: treść błędów `{ code, reason }` / `VALIDATION_FAILED`, schematy formularzy i typy samego frontendu (np. `AccountActionOutcome`, filtry list).
- **Nie edytuj** `libs/shared/util-api-contracts/src/generated/` ręcznie. Katalog nie jest formatowany Prettierem ani lintowany (`.prettierignore`, `eslint.config.mjs`), a Knip nie sprawdza w nim nieużywanych eksportów.
- **Endpointy wewnętrzne** (`…/internal/…`, polityka `Internal`) są usuwane z opisu (`HideInternalEndpointsFilter`).
- **Mocki i fixture'y** muszą spełniać kontrakt (`id` to UUID, bo w C# to `Guid`; wszystkie pola odpowiedzi, także `null`). Typuj je wygenerowanym typem (`const account: AccountDto = …`, w e2e `json(route, 200, { … } satisfies PhotoEventPageDto)`): `npm run check` uruchamia też typecheck `web-e2e`, więc zmiana backendu wychodzi przy kompilacji.

## Stan

Wszystkie biblioteki data-access (`account`, `auth`, `admin`, `notifications`, `photo-drop`, `dashboard/data-access-layout`, `shared/data-access-feature-flags`) i mocki e2e używają wygenerowanych kontraktów (2026-12-08).

## Dlaczego Hey API

Porównałem Hey API i Orval (2026-12-08). Hey API ma potwierdzoną obsługę Zod Mini (`compatibilityVersion: 'mini'`, od 0.80), na której opiera się frontend. W dokumentacji Orvala nie znalazłem Zod Mini. Generujemy tylko typy i schematy: klienty HTTP zostają ręczne w data-access (interceptory, `errorToast`, opcje TanStack Query), bo klient Angular w Hey API jest w becie. Wersja jest przypięta dokładnie (`-E`), bo Hey API ma wersje 0.x i zmienia wynik między wydaniami: aktualizuj ją świadomie i przejrzyj diff `src/generated/`.
