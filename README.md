<div align="center">

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/logo-mark-dark.svg">
  <img src="docs/images/logo-mark-light.svg" alt="FR-TECH logo" width="96" height="96">
</picture>

# FR-TECH

**Useful tools do not have to cost money.**

A set of free web apps for everyday use: one account, modules in the browser, no installation and no fees.

![.NET 11](https://img.shields.io/badge/.NET-11-512BD4?logo=dotnet&logoColor=white)
![Angular 22](https://img.shields.io/badge/Angular-22-DD0031?logo=angular&logoColor=white)
![Nx](https://img.shields.io/badge/Nx-24-143055?logo=nx&logoColor=white)
![PostgreSQL](https://img.shields.io/badge/PostgreSQL-17-4169E1?logo=postgresql&logoColor=white)
![RabbitMQ](https://img.shields.io/badge/RabbitMQ-4-FF6600?logo=rabbitmq&logoColor=white)
![Redis](https://img.shields.io/badge/Redis-8-DC382D?logo=redis&logoColor=white)
![Docker](https://img.shields.io/badge/Docker-ready-2496ED?logo=docker&logoColor=white)

[Features](#features) · [Screenshots](#screenshots) · [Architecture](#architecture) · [Running](#running) · [Documentation](#documentation)

</div>

<p align="center">
  <img src="docs/images/landing-light.png" alt="FR-TECH home page in the light theme" width="900">
</p>

## Features

| | Module | What it does |
|---|---|---|
| 🌐 | **Public pages** | Landing `/`, CV and collaboration `/cv`, terms with the privacy and cookie policy `/terms`, cookie consent banner. |
| 🔐 | **Account** | Registration with e-mail confirmation, sign-in with a password and with Google, "Zapamiętaj mnie", password reset, preferences (theme, PL/EN language, e-mails), unsubscribing from e-mails with one link. |
| 🧩 | **Dashboard** `/app` | Your own grid of module tiles (desktop and mobile separately), pinning modules from the side menu, light and dark theme. |
| 📸 | **Photo collection** | The organizer creates an event and connects their Google Drive. Guests scan a QR code or open a link and upload photos without creating an account, straight to the organizer's folder; optional PIN. |
| 🛡️ | **Administration** | User list with filters and CSV export, roles, modules per person, blocks, deletion with 30-day restore, audit, announcements and messages to selected users. |
| 🔔 | **Notifications** | A bell with app updates and administrator messages live (SignalR) and by e-mail. |

The app also works as a PWA, and through Capacitor it is prepared for Android and iOS.

## Screenshots

<table>
  <tr>
    <td width="50%"><img src="docs/images/landing-dark.png" alt="Home page in the dark theme"></td>
    <td width="50%"><img src="docs/images/login.png" alt="Sign-in with a password or a Google account"></td>
  </tr>
  <tr>
    <td align="center"><sub>Home page, dark theme</sub></td>
    <td align="center"><sub>Sign-in and registration (also Google)</sub></td>
  </tr>
  <tr>
    <td><img src="docs/images/dashboard-dark.png" alt="Dashboard with module tiles"></td>
    <td><img src="docs/images/dashboard-light.png" alt="Dashboard in the light theme"></td>
  </tr>
  <tr>
    <td align="center"><sub>Dashboard with module tiles</sub></td>
    <td align="center"><sub>The same dashboard in the light theme</sub></td>
  </tr>
  <tr>
    <td><img src="docs/images/photo-drop-new.png" alt="New event wizard of the photo collection"></td>
    <td><img src="docs/images/admin.png" alt="Admin panel"></td>
  </tr>
  <tr>
    <td align="center"><sub>Photo collection: event wizard</sub></td>
    <td align="center"><sub>Admin panel</sub></td>
  </tr>
</table>

<p align="center">
  <img src="docs/images/landing-mobile.png" alt="Home page on a phone" width="260"><br>
  <sub>Phone view</sub>
</p>

## Architecture

```mermaid
flowchart LR
    B[Browser / PWA] --> W["web<br/>nginx + Angular"]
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
    P -.-> D[(Google Drive)]
    I & N & P & A & M --- DB[(PostgreSQL)]
    G & P --- R[(Redis)]
```

| Service | Role |
|---|---|
| **Gateway** | The only entry point from outside (YARP): CORS, request limits per IP, blocking of internal endpoints, cache of public responses in Redis. |
| **Identity** | Accounts, session (JWT 15 min + rotated refresh token), Google sign-in, preferences, dashboard layout, administration and audit. |
| **ActionTokens** | One-time and time-limited action tokens: e-mail confirmation, password reset, unsubscribe. Internal only. |
| **Mailer** | Sending e-mails from a RabbitMQ queue, PL/EN templates (Handlebars, MailKit). |
| **Notification** | The bell: REST and a SignalR hub, administrator announcements and sends, notification e-mails. |
| **PhotoDrop** | Photo collection: events, a Google Drive connection per event (AES-256-GCM tokens), a guest page with limits and a PIN. |
| **FeatureFlags** | Global module flags (`dashboard`, `management`, `photoDrop`). |

Every service has **Api / Application / Core / Infrastructure** layers, its own CQRS, FluentValidation validation and `{ code, reason }` errors in Polish and English. Communication between services: HTTP with an internal JWT token or RabbitMQ (MassTransit with the EF outbox/inbox).

**Frontend** (`frontend/`): Nx 24 + Angular 22 (zoneless, signals, Signal Forms), TanStack Query, NgRx SignalStore, Zod, Transloco, zard/ui + Tailwind CSS 4, Vitest and Playwright tests.

### Repository structure

```
microservices/          .NET 11 services (each: X.Api, X.Application, X.Core, X.Infrastructure) and Shared
microservices-tests/    testy jednostkowe xUnit
frontend/               Nx + Angular: apps/web, apps/web-e2e, libs/<domena>/<typ>
docs/                   architecture, security, deployment, Google setup
.github/workflows/      publishes images to ghcr.io from the prod branch
```

## Running

Requirements: Docker Desktop, .NET 11 SDK, Node 24 (`nvm use 24.23.0`).

```powershell
# infrastruktura: Postgres, RabbitMQ, Redis
cd deploy/local
docker compose up -d

# backend: the "Backend" run configuration in Rider, or each service separately
dotnet run --project microservices/Identity/Identity.Api --launch-profile http

# frontend: http://localhost:4200
cd frontend
npm install
npm start
```

The whole stack in Docker (http://localhost:8080) and details of both variants: [LOCAL-SETUP.md](LOCAL-SETUP.md).

```bash
dotnet build FrTech.sln     # backend
dotnet test FrTech.sln      # testy backendu
cd frontend && npm run check   # format, lint, tests, build, typecheck, dependencies
```

## Deployment

Work happens on the `develop` branch. A pull request `develop` → `prod` runs the **Publish Services** workflow, which builds the service images and publishes them to GitHub Container Registry; production (Portainer + Watchtower) pulls them on its own. Description: [docs/PRODUCTION-DEPLOYMENT.md](docs/PRODUCTION-DEPLOYMENT.md).

## Documentation

| Document | About |
|---|---|
| [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) | How the app works: session, permissions, modules, decisions |
| [docs/SECURITY-AUDIT.md](docs/SECURITY-AUDIT.md) | Security audit and recommendations |
| [docs/PRODUCTION-DEPLOYMENT.md](docs/PRODUCTION-DEPLOYMENT.md) | Production deployment, secrets, configuration |
| [docs/CLOUD-SETUP.md](docs/CLOUD-SETUP.md) | Google sign-in and Google Drive |
| [LOCAL-SETUP.md](LOCAL-SETUP.md) | Running and testing locally |
| [frontend/README.md](frontend/README.md) | Frontend commands, Docker image with the PWA |
