<div align="center">

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/logo-mark-dark.svg">
  <img src="docs/images/logo-mark-light.svg" alt="Logo FR-TECH" width="96" height="96">
</picture>

# FR-TECH

**Przydatne narzędzia nie muszą kosztować.**

Zestaw darmowych aplikacji webowych na co dzień: jedno konto, moduły w przeglądarce, bez instalacji i bez opłat.

![.NET 11](https://img.shields.io/badge/.NET-11-512BD4?logo=dotnet&logoColor=white)
![Angular 22](https://img.shields.io/badge/Angular-22-DD0031?logo=angular&logoColor=white)
![Nx](https://img.shields.io/badge/Nx-24-143055?logo=nx&logoColor=white)
![PostgreSQL](https://img.shields.io/badge/PostgreSQL-17-4169E1?logo=postgresql&logoColor=white)
![RabbitMQ](https://img.shields.io/badge/RabbitMQ-4-FF6600?logo=rabbitmq&logoColor=white)
![Redis](https://img.shields.io/badge/Redis-8-DC382D?logo=redis&logoColor=white)
![Docker](https://img.shields.io/badge/Docker-ready-2496ED?logo=docker&logoColor=white)

[Funkcje](#funkcje) · [Zrzuty ekranu](#zrzuty-ekranu) · [Architektura](#architektura) · [Uruchomienie](#uruchomienie) · [Dokumentacja](#dokumentacja)

</div>

<p align="center">
  <img src="docs/images/landing-light.png" alt="Strona główna FR-TECH w jasnym motywie" width="900">
</p>

## Funkcje

| | Moduł | Co robi |
|---|---|---|
| 🌐 | **Strony publiczne** | Landing `/`, CV i współpraca `/cv`, regulamin z polityką prywatności i cookies `/terms`, baner zgody na cookies. |
| 🔐 | **Konto** | Rejestracja z potwierdzeniem e-maila, logowanie hasłem i przez Google, „Zapamiętaj mnie”, reset hasła, preferencje (motyw, język PL/EN, maile), wypisanie z maili jednym linkiem. |
| 🧩 | **Pulpit** `/app` | Własna siatka kafelków z modułami (desktop i mobile osobno), przypinanie modułów z menu bocznego, jasny i ciemny motyw. |
| 📸 | **Zbiórka zdjęć** | Organizator tworzy wydarzenie i łączy swój Dysk Google. Goście skanują kod QR albo otwierają link i wysyłają zdjęcia bez zakładania konta, prosto do folderu organizatora; opcjonalny PIN. |
| 🛡️ | **Administracja** | Lista użytkowników z filtrami i eksportem CSV, role, moduły per osoba, blokady, usuwanie z 30-dniowym przywróceniem, audyt, ogłoszenia i wiadomości do wybranych. |
| 🔔 | **Powiadomienia** | Dzwonek z aktualizacjami aplikacji i komunikatami administratora na żywo (SignalR) oraz mailem. |

Aplikacja działa też jako PWA, a przez Capacitor przygotowana jest pod Androida i iOS.

## Zrzuty ekranu

<table>
  <tr>
    <td width="50%"><img src="docs/images/landing-dark.png" alt="Strona główna w ciemnym motywie"></td>
    <td width="50%"><img src="docs/images/login.png" alt="Logowanie hasłem lub kontem Google"></td>
  </tr>
  <tr>
    <td align="center"><sub>Strona główna, ciemny motyw</sub></td>
    <td align="center"><sub>Logowanie i rejestracja (także Google)</sub></td>
  </tr>
  <tr>
    <td><img src="docs/images/dashboard-dark.png" alt="Pulpit z kafelkami modułów"></td>
    <td><img src="docs/images/dashboard-light.png" alt="Pulpit w jasnym motywie"></td>
  </tr>
  <tr>
    <td align="center"><sub>Pulpit z kafelkami modułów</sub></td>
    <td align="center"><sub>Ten sam pulpit w jasnym motywie</sub></td>
  </tr>
  <tr>
    <td><img src="docs/images/photo-drop-new.png" alt="Kreator nowego wydarzenia Zbiórki zdjęć"></td>
    <td><img src="docs/images/admin.png" alt="Panel administratora"></td>
  </tr>
  <tr>
    <td align="center"><sub>Zbiórka zdjęć: kreator wydarzenia</sub></td>
    <td align="center"><sub>Panel administratora</sub></td>
  </tr>
</table>

<p align="center">
  <img src="docs/images/landing-mobile.png" alt="Strona główna na telefonie" width="260"><br>
  <sub>Widok na telefonie</sub>
</p>

## Architektura

```mermaid
flowchart LR
    B[Przeglądarka / PWA] --> W["web<br/>nginx + Angular"]
    W --> G["Gateway<br/>YARP"]
    G --> I[Identity]
    G --> N[Notification]
    G --> P[PhotoDrop]
    G --> F[FeatureFlags]
    I -- HTTP internal --> A[ActionTokens]
    I -- RabbitMQ --> M[Mailer]
    N -- RabbitMQ --> M
    N -- HTTP internal --> I
    I -- RabbitMQ --> P
    P -- RabbitMQ --> N
    P -.-> D[(Dysk Google)]
    I & N & P & A & M --- DB[(PostgreSQL)]
    G & P --- R[(Redis)]
```

| Serwis | Rola |
|---|---|
| **Gateway** | Jedyne wejście z zewnątrz (YARP): CORS, limity zapytań per IP, blokada endpointów wewnętrznych, cache odpowiedzi publicznych w Redisie. |
| **Identity** | Konta, sesja (JWT 15 min + rotowany refresh token), logowanie Google, preferencje, układ pulpitu, administracja i audyt. |
| **ActionTokens** | Jednorazowe i czasowe tokeny akcji: potwierdzenie e-maila, reset hasła, wypisanie. Tylko wewnętrzny. |
| **Mailer** | Wysyłka maili z kolejki RabbitMQ, szablony PL/EN (Handlebars, MailKit). |
| **Notification** | Dzwonek: REST i hub SignalR, ogłoszenia i wysyłki administratora, maile o powiadomieniach. |
| **PhotoDrop** | Zbiórka zdjęć: wydarzenia, połączenie z Dyskiem Google per wydarzenie (tokeny AES-256-GCM), strona gościa z limitami i PIN-em. |
| **FeatureFlags** | Globalne flagi modułów (`dashboard`, `management`, `photoDrop`). |

Każdy serwis ma warstwy **Api / Application / Core / Infrastructure**, własne CQRS, walidację FluentValidation i błędy `{ code, reason }` po polsku i angielsku. Komunikacja między serwisami: HTTP z wewnętrznym tokenem JWT albo RabbitMQ (MassTransit z outboxem/inboxem EF).

**Frontend** (`frontend/`): Nx 24 + Angular 22 (zoneless, signals, Signal Forms), TanStack Query, NgRx SignalStore, Zod, Transloco, zard/ui + Tailwind CSS 4, testy Vitest i Playwright.

### Struktura repozytorium

```
microservices/          serwisy .NET 11 (każdy: X.Api, X.Application, X.Core, X.Infrastructure) i Shared
microservices-tests/    testy jednostkowe xUnit
frontend/               Nx + Angular: apps/web, apps/web-e2e, libs/<domena>/<typ>
docs/                   architektura, bezpieczeństwo, wdrożenie, konfiguracja Google
.github/workflows/      publikacja obrazów do ghcr.io z brancha prod
```

## Uruchomienie

Wymagania: Docker Desktop, .NET 11 SDK, Node 24 (`nvm use 24.23.0`).

```powershell
# infrastruktura: Postgres, RabbitMQ, Redis
cd deploy/local
docker compose up -d

# backend: konfiguracja „Backend” w Riderze albo każdy serwis osobno
dotnet run --project microservices/Identity/Identity.Api --launch-profile http

# frontend: http://localhost:4200
cd frontend
npm install
npm start
```

Cały stos w Dockerze (http://localhost:8080) i szczegóły obu wariantów: [URUCHOMIENIE-LOKALNE.md](URUCHOMIENIE-LOKALNE.md).

```bash
dotnet build MyApp.sln     # backend
dotnet test MyApp.sln      # testy backendu
cd frontend && npm run check   # format, lint, testy, build, typecheck, zależności
```

## Wdrożenie

Praca odbywa się na branchu `develop`. Pull request `develop` → `prod` uruchamia workflow **Publish Services**, który buduje obrazy serwisów i publikuje je w GitHub Container Registry; produkcja (Portainer + Watchtower) pobiera je sama. Opis: [docs/WDROZENIE-PRODUKCJA.md](docs/WDROZENIE-PRODUKCJA.md).

## Dokumentacja

| Dokument | O czym |
|---|---|
| [docs/ARCHITEKTURA.md](docs/ARCHITEKTURA.md) | Jak działa aplikacja: sesja, uprawnienia, moduły, decyzje |
| [docs/AUDYT-BEZPIECZENSTWA.md](docs/AUDYT-BEZPIECZENSTWA.md) | Audyt bezpieczeństwa i rekomendacje |
| [docs/WDROZENIE-PRODUKCJA.md](docs/WDROZENIE-PRODUKCJA.md) | Wdrożenie na produkcję, sekrety, konfiguracja |
| [docs/KONFIGURACJA-CHMUR.md](docs/KONFIGURACJA-CHMUR.md) | Logowanie Google i Dysk Google |
| [URUCHOMIENIE-LOKALNE.md](URUCHOMIENIE-LOKALNE.md) | Uruchomienie i testy lokalnie |
| [frontend/README.md](frontend/README.md) | Polecenia frontendu, obraz Dockera z PWA |
