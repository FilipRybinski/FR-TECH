# Dashboard with tiles and the Photo collection ("Zbiórka zdjęć") module (PhotoDrop): specification for the backend and frontend

> The current PhotoDrop scope covers Google Drive only. The description of the other integrations below is a historical proposal and needs a separate decision before implementation.

Status: **proposal of 2026-12-06, version 2** (added: cloud connection per event, connection test, three clouds, guides, completeness review § 10) (design session with the user). The contract applies only once the backend enters it in `HANDOFF.md` → "Contract changes" (Contract changes) (HANDOFF rule: the source of truth is the C# code).
Statuses: `HANDOFF.md`, rows "Pulpit: …" and "PhotoDrop: …". Open decisions: § 9. Until they are made, the default values described with each of them apply.

---

## 0. Visual design

- Canvas: **https://claude.ai/artifact/S37Kndn7RkbJ7hfdhCw6hf** ("FR-TECH – Pulpit i moduł Zbiórka zdjęć"). The canvas is private to the user. If you do not have access to it, ask for the link.
- It is a **separate canvas**, as with the admin panel. It is not part of `frontend/.fr-tech-design/`, because the designer's canvas overwrites that folder. Take texts, layout and colors from the canvas, and colors always through theme tokens. When the designer moves the screens to their canvas, `.fr-tech-design` wins.
- Artboards with the dark theme ("(ciemny)" in the title) show the same screen in `.dark`. Every screen must work in both themes and at widths of 390, 768 and 1440 px.

| Artboard | Route | What it shows |
|---|---|---|
| `Main` | `/app/dashboard` | dashboard with tiles, the tile's ⋯ menu, pins in the sidebar (they work in Play mode) |
| `DashboardEdit` | same | "Ułóż kafelki" (Arrange tiles) mode: visible grid, dragging with a drop-position preview, resize handle |
| `DashboardEmpty` | same | empty dashboard: illustration + 2-step instructions + "Dodaj pierwszy kafelek" (Add the first tile) |
| `AddTile` | same | "Dodaj kafelek" (Add tile) dialog (choice of module and size) |
| `Sidebar`, `TopBar`, `TileGrid`, `ModuleArt`, `Qr` | – | components (sidebar with pins, tile grid, module illustrations, QR code) |
| `DashboardMobile`, `DashboardEditMobile`, `DashboardEmptyMobile`, `MobileMenuPin`, `TileSheetMobile`, `AddTileMobile` | same at 390 px | 2-column grid, slide-out menu with pins, bottom sheets |
| `PhotoEvents`, `PhotoEventsEmpty` | `/app/photo-drop` | list of events (tabs Active / Closed / Archive), empty state |
| `EventCreate`, `EventCreateCloud`, `EventCreateTest`, `EventCreateTestFail`, `EventCreateRules`, `EventCreateDone` | `/app/photo-drop/new` | 4-step wizard: Event → Cloud (cloud choice, connection **for this event**, folder, **mandatory connection test** – successful / failed) → Rules → Done (QR + link) |
| `EventDetail`, `EventClose`, `EventDetailClosed`, `EventDetailCloudError` | `/app/photo-drop/:eventId` | details, sharing, statistics, recent photos, rules, **"Połączenie z chmurą" (Cloud connection) card** (account, last test, when it expires, "Testuj połączenie" (Test connection), "Połącz ponownie / zmień chmurę" (Reconnect / change cloud)); the "Zakończyć zbiórkę?" (End the collection?) dialog; closed state (cloud access removed); lost Drive access |
| `QrPoster` | `/app/photo-drop/:eventId/poster` | A5 poster for printing |
| `PhotoEventsMobile`, `EventCreate*Mobile`, `EventDetailMobile`, `EventCloseMobile` | same at 390 px | organizer on a phone |
| `GuestUpload`, `GuestPin`, `GuestUploading`, `GuestOffline`, `GuestDone` | `/e/:code` | guest page without sign-in: start, PIN, upload with progress, offline with a queue, thank-you |
| `GuestClosed`, `GuestInvalid`, `GuestUnavailable` | `/e/:code` | collection ended / wrong link / temporarily unavailable |
| `GuestDesktop` | `/e/:code` (≥ 640 px) | guest page on a computer (drag and drop) |
| `CloudGuide`, `CloudGuideOneDrive`, `CloudGuideDropbox`, `CloudGuideMobile`, `CloudGuideMobileDropbox` | `/app/photo-drop/clouds` (`?provider=`) | "Jak połączyć chmurę" (How to connect a cloud): **guides only** (the connection is set up in the wizard, per event) – **a guide per cloud** (what you need, where the photos go, what we have access to, steps, consent screen, disconnecting, problems) |
| `Security` | – | photo flow, access scope per cloud, guarantees, limitations, decision A/B |

---

## 1. Sidebar cleanup (first, without the backend)

Today `APP_MODULES` (`libs/dashboard/feature-shell/src/lib/modules.ts`) has 6 entries. Five of them (Projects, Messages, Calendar, Files, Settings) are empty `ModulePage` templates with skeletons from the mockup. User decision of 2026-12-06 (ADMIN-PANEL § 2): the panel must not suggest features that do not exist.

- Remove `projects`, `messages`, `calendar`, `files`, `settings`: from `APP_MODULES`, `ModuleSlug`, i18n (`dashboard.modules.*`, `dashboard.page.*`), `titles.*`, tests and the `:module` route. `ModulePage` (the skeleton) goes away.
- `APP_MODULES` becomes the **module registry** (single source of truth for the sidebar, tiles, guards and the admin panel):

```ts
interface AppModuleDef {
  key: 'photo-drop' | 'admin';         // module key = key in deniedModules (ADMIN-PANEL § 2)
  path: string;                         // APP_PATHS: '/app/photo-drop', '/app/admin'
  icon: string;                         // lucideCamera, lucideShield
  label: DashboardKey; description: DashboardKey;
  flag?: FeatureFlagKey;                // 'photoDrop'; admin without a flag
  access?: 'staff';                     // admin only for Staff
  tile: { art: 'photo' | 'admin'; sizes: TileSize[]; summary?: () => Promise<TileSummary> };
}
```

- Sidebar: "Nawigacja" (Navigation) → **Pulpit** (Dashboard), then the **"Moduły"** (Modules) heading with the modules the user has access to (flag + `!deniedModules.includes(key)` + role), and at the end the note "Kliknij pinezkę, aby dodać moduł na pulpit." (Click the pin to add a module to the dashboard.) (mockup `Sidebar`). The "Administracja" (Administration) section with its sub-items from ADMIN-PANEL stays unchanged when the user is in `/app/admin/**`.
- Dashboard and Preferences are **not** modules that can be pinned.

---

## 2. Dashboard with tiles

### 2.1 Behavior (mockups `Main`, `DashboardEdit`, `DashboardEmpty`, `AddTile`, `*Mobile`)

- **Tile** = a shortcut to a module the user has access to. It has the module illustration (`ModuleArt`), name, a short description and live data from the module. Each module at most once.
- **Grid**: desktop 4 columns, row 168 px, gap 16 px; mobile (< 640 px) 2 columns, row 116 px, gap 12 px. Tile = `{ module, x, y, w, h }` (1-based), `w` 1–4 (mobile 1–2), `h` 1–3. Empty cells are allowed (the user places tiles wherever they want).
- **Content depends on size**: 1×1 is the illustration, name and one line of data (`line`). `w ≥ 2` is the illustration on the left, the description and 3 statistics. `h ≥ 2` adds a list (e.g. active collections). The "Otwórz →" (Open →) link appears from 2×1 / 1×2 upward, and in 1×1 the name is clickable.
- **Pinning**:
  - desktop: a pin next to the module in the sidebar (visible on hover or focus, always visible and filled when pinned; `aria-pressed`, `aria-label` "Przypnij do pulpitu: {moduł}" (Pin to dashboard: {module}) / "Odepnij…" (Unpin…), tooltip), also in the collapsed sidebar (pin in the icon tooltip),
  - mobile: a 44×44 pin in the slide-out menu, always visible,
  - the "Dodaj kafelek" (Add tile) button (a dialog with the list of available modules, pinned ones greyed out with "Na pulpicie" (On the dashboard), size "Mały" 1×1 / "Szeroki" 2×1 / "Duży" 2×2 (Small / Wide / Large)),
  - a new tile goes to the **first free cell** (from the top, from the left). From the pin it has size 1×1.
- **"Ułóż kafelki"** (Arrange tiles) (toggle button, `aria-pressed`, "Gotowe" (Done) in edit mode):
  - under the tiles the grid cells are visible (dashed border, `muted` background) plus one empty row at the bottom, so there is somewhere to drop,
  - a tile is dragged by its whole surface (cursor `grab`). The drop-position preview is a `primary` rectangle with the size "2×2" and the text "upuść tutaj" (drop here) or "pozostałe zjadą w dół" (the others will move down),
  - **resize handle** in the bottom-right corner (32×32, `primary`, cursor `nwse-resize`): dragging it onto a cell sets `w`/`h` so that the tile ends on that cell, clamped to the ranges,
  - **collisions**: the moved or enlarged tile takes precedence, and overlapping tiles move down (below it), cascading. The `place()` algorithm is in `TileGrid.dc.html`; port it 1:1 as a pure function with tests,
  - on mobile, the grab starts after a 400 ms press (CDK `cdkDragStartDelay`), resize handle as on desktop,
  - on a tile in edit mode: a badge with a handle and the size ("2×2"), dashed `brand` border.
- **Without mouse and gestures** (WCAG 2.5.7): the tile's ⋯ menu (desktop popover `role="menu"`, mobile bottom sheet) contains "Otwórz moduł" (Open module), "Rozmiar" (Size) (presets: desktop 1×1, 2×1, 2×2, 4×1; mobile 1×1, 2×1, 1×2, 2×2; unavailable ones greyed out), "Przesuń o jedno pole" (Move by one cell) (←↑↓→) and "Odepnij z pulpitu" (Unpin from dashboard) (`destructive`). After each change focus returns to the ⋯ button of the moved tile, and a message goes to `aria-live` ("Przeniesiono kafelek Zbiórka zdjęć na kolumnę 3, wiersz 1").
- **Snackbar** (§ 4.10 SPEC, Success variant) after every change: "Przypięto do pulpitu", "Odpięto z pulpitu", "Dodano kafelek", "Przeniesiono kafelek", "Zmieniono rozmiar kafelka" (Pinned / Unpinned / Tile added / Tile moved / Tile resized); description "Układ pulpitu zapisany na Twoim koncie." (Dashboard layout saved to your account.) A save error gives an Error snackbar and restores the previous layout.
- **Empty state** (no saved layout or an empty list): a card with the `pulpit` illustration, "Twój pulpit jest jeszcze pusty" (Your dashboard is still empty), 2 steps ("Kliknij pinezkę przy module w menu bocznym.", "Ułóż kafelki na siatce i wybierz ich rozmiar."), a single button "Dodaj pierwszy kafelek" (simplified after the user's remark of 2026-12-06). With an empty dashboard, the pin of the first module in the sidebar is visible right away as a hint.
- A module the user lost access to (flag, `deniedModules`, role) **disappears from the dashboard, but not from the saved layout**. It returns to the same place when access returns. The empty space it leaves stays.

### 2.2 Saving the layout: backend (Identity)

**Where:** in the **Identity** service, next to preferences. The dashboard layout is a UI setting of a specific account, which has the same life cycle as `UserPreferences` (deleted together with the account). A separate microservice for a single table would be overkill. When more UI settings arrive, they can be split out into a `UserSettings` service. We do not put the layout in `IdentityDto` or in `UpdatePreferences`, so as not to enlarge the sign-in response. It is a separate resource, fetched only on the dashboard.

| Method | Path | Request | Response |
|---|---|---|---|
| GET | `/Identity/Dashboard` | – | 200 `DashboardLayoutDto`; nothing saved → 200 `{ version: 0, desktop: [], mobile: null }` |
| PUT | `/Identity/Dashboard` | `{ version, desktop: TileDto[], mobile: TileDto[] \| null }` | 200 `DashboardLayoutDto` (new `version`); 409 `DASHBOARD_CONFLICT` (different `version` – another device saved earlier); 400 validation |

```
TileDto            { module: string, x: int, y: int, w: int, h: int }
DashboardLayoutDto { version: int, desktop: TileDto[], mobile: TileDto[] | null, updatedAt: string }
```

- Validation (FluentValidation, field codes as in Identity): `module` from the list of known keys (`photo-drop`, `admin`; the list in configuration/a constant shared with `deniedModules`), no duplicates, max 12 tiles; desktop: `1 ≤ w ≤ 4`, `1 ≤ h ≤ 3`, `x + w − 1 ≤ 4`, `1 ≤ y ≤ 100`; mobile: `w ≤ 2`, `x + w − 1 ≤ 2`; **no overlapping** (`TILES_OVERLAP`). Codes: `InvalidValue`, `TILES_OVERLAP`, `TOO_MANY_TILES`, `UNKNOWN_MODULE`.
- `mobile: null` = no separate layout. The frontend derives it from desktop: order by (y, x), `w = min(w, 2)`, placement from the top. The first change on a phone saves `mobile` explicitly.
- Model: table `DashboardLayouts` (`UserId` PK/FK → `Users`, `Desktop jsonb`, `Mobile jsonb null`, `Version int` – concurrency token, `UpdatedAt`). Migration `AddDashboardLayout`. Account deletion (ADMIN-PANEL B7) deletes it by cascade.
- Policy: signed in (External). No module access check: a saved layout may contain a module without access; the frontend only hides it (§ 2.1).

### 2.3 Data on tiles (the module's `summary`)

Every module with a tile exposes a lightweight summary endpoint (60 s Redis cache on the module side):

- PhotoDrop: `GET /PhotoDrop/summary` → `{ activeEvents, photosTotal, photosToday, events: [{ id, name, photos, closesAt|null, status }] (max 3, active) }`.
- Administration: from the existing `GET /Identity/admin/users` (`counts.pending`, `total`) and `GET /Notification/admin/sent` (ADMIN-PANEL).
- Frontend: TanStack Query, `staleTime` 60 s, **each tile fetches separately** (an error in one does not break the dashboard; the tile then shows only the illustration, description and "Nie udało się wczytać danych" (Could not load data) without a snackbar: `errorToast('none')`). Loading: statistics skeleton.

### 2.4 Dashboard: frontend

- **Libraries**: `libs/dashboard/feature-home` (`DashboardHomePage`, the "Dodaj kafelek" dialog, empty state), `libs/dashboard/ui-tile-grid` (grid, tile, handles, pure functions `place`, `findSpot`, `deriveMobile` with tests), `libs/dashboard/data-access-layout` (`DashboardLayoutApi`, Zod from the contract entry, `DashboardLayoutStore`). Module illustrations as SVG components with tokens in `libs/shared/ui` (`<app-module-art kind>`), ported from `ModuleArt.dc.html`.
- **Grid**: CSS grid (`grid-template-columns: repeat(cols, minmax(0,1fr))`, `grid-auto-rows`) and explicit `grid-column: x / span w; grid-row: y / span h`. Dragging and resizing through Angular CDK (`cdkDrag` with `cdkDragBoundary`, converting the pointer position to a cell in `cdkDragMoved`, preview as a separate element, drop through `place()`). **No** `cdkDropList` (it is a 1D list, not a 2D grid). We do not add an external library (e.g. gridstack) without a decision (§ 9 D7).
- **Saving**: optimistic, `PUT` with a 600 ms debounce after the last change (a drag = one change). A copy in `localStorage` (`fr-dashboard:{userId}`), from which the dashboard renders immediately at startup and offline. On 409, fetch the fresh layout, show a Warning snackbar "Pulpit zmienił się na innym urządzeniu" (The dashboard changed on another device) and overwrite the local one. Offline: changes are queued and sent after `online`.
- **The pin in the sidebar** calls the same `DashboardLayoutStore.toggle(key)` (sidebar and dashboard are one state).
- `prefers-reduced-motion`: no movement animation (immediate placement).
- PL and EN texts (Transloco), verbatim from the mockups.

---

## 3. The Photo collection ("Zbiórka zdjęć") module – feature description

The organizer (a signed-in user with access to the module) creates an **event** (wedding, birthday, company party), connects their **cloud** (Google Drive, Microsoft OneDrive or Dropbox) and gets a **QR code and a link**. Guests without an account open the link, pick or take photos and send them. The photos land in the event folder in the organizer's cloud. The organizer can **close** the collection (the link and QR stop working; it can be reopened) or **archive** it (additionally hidden from the list, view only).

- Name in the UI: **"Zbiórka zdjęć"** (EN: "Photo drop"). Service: **`PhotoDrop`**. Module key: `photo-drop`. Flag: `photoDrop`.
- Frontend routes (`APP_PATHS`): `photoDrop` `/app/photo-drop`, `photoDropNew` `/app/photo-drop/new`, `photoDropEvent` `/app/photo-drop/:eventId`, `photoDropEdit` `/app/photo-drop/:eventId/edit` (wizard without step 4, with fields filled in), `photoDropPoster` `/app/photo-drop/:eventId/poster`, `photoDropClouds` `/app/photo-drop/clouds` (guides) (query `provider=google|onedrive|dropbox`), **guest** `guestUpload` `/e/:code`.

### 3.1 Event life cycle

```
            create (wizard, folder on Drive)
                     │
                     ▼
   ┌──────────►  ACTIVE  ──── closesAt passed (job) ────┐
   │ reopen        │ close                              │
   │               ▼                                    ▼
   └─────────── CLOSED ◄────────────── restore ──── ARCHIVED
                   │ archive ─────────────────────────► ▲
                   └──── close {archive: true} from ACTIVE ┘
   DELETE (from any state): deletes data in FR-TECH, the folder and photos stay on Drive
```

- **The cloud connection is per event** (user decision of 2026-12-06): set up in step 2 of the wizard, mandatorily tested (§ 4.7), used only by that event. **On transition to closed/archived** (manually, automatically after `closesAt`, by deleting the event or by deleting the account) the token is **revoked and deleted** after a 30-minute window for finishing uploads. **Reopening** requires reconnecting the cloud and a successful test (the same folder and the same code if the account matches; a different account → a new folder).
- **active**: `/e/{code}` accepts photos.
- **closed**: `/e/{code}` returns 410 `EVENT_CLOSED` and the guest sees "Zbiórka zakończona" (Collection ended). "Otwórz ponownie" (Reopen) (= wizard step 2: connect + test, then `reopen`) restores **the same code**. In the details there are no thumbnails (we no longer have access); there is a link "Otwórz folder w chmurze ↗" (Open the folder in the cloud ↗) (the saved `folderWebUrl`). When `closesAt` is in the past, it must be changed or cleared on reopening (400 `CLOSES_AT_IN_PAST`).
- **archived**: like closed, plus the "Archiwum" (Archive) tab, view only (no editing, no new link). "Przywróć" (Restore) moves it to closed.
- Uploads started before closing (session issued, upload in progress) **may finish**: `complete` accepts an upload whose session was issued before `closedAt`, for up to 30 minutes.
- **New link** (`rotate-code`): a new code, and the old one stops working immediately and gives 404 ("Nie znaleźliśmy tej zbiórki" (We could not find this collection)). Printed posters must be replaced, which the text under the button says.
- **Loss of Drive access** (token revoked, `invalid_grant`, storage quota exceeded): the event gets `EventStorage.Status = error`. The guest sees "Zbiórka chwilowo niedostępna" (Collection temporarily unavailable) (503 `STORAGE_UNAVAILABLE`), the organizer a banner "Brak dostępu do Dysku Google" (No access to Google Drive) and a notification in the bell (once per connection).

### 3.2 Guest page `/e/:code` (mockups `Guest*`)

- Public (`publicGuard`), `noindex`, without the app navbar. Top bar: logo + "· Zbiórka zdjęć", theme switch and "PL / EN" (guest, § 4.9 SPEC, saved in `localStorage`). No bell (a one-time page, decorations are unnecessary): **note for the design**, this is an exception to § 4.6 and must be confirmed in HANDOFF.
- Start: cover (if any), date · "Zbiórkę prowadzą: {organizerLabel}" (Collection run by: {organizerLabel}), name (H1), greeting, the field "Twoje imię" (Your name) (optional / required / hidden – `guestNameMode`), **"Zrób zdjęcie"** (Take a photo) (`<input type="file" accept="image/*" capture="environment">`) and **"Wybierz z galerii"** (Choose from gallery) (`multiple`, `accept` from the event's types), limits, consent with links to the terms of service and the privacy policy.
- PIN (when `requiresPin`): 4 digit fields, `inputmode="numeric"`, auto-advance, pasting the whole code. Error "Nieprawidłowy kod" (Invalid code); after 5 attempts a 15-minute lockout ("Spróbuj ponownie za 14 min" (Try again in 14 min)).
- Uploading: title "Wysyłanie: 3 z 6" (Uploading: 3 of 6), an overall bar (`role="progressbar"`), a list of files with a thumbnail (local, `URL.createObjectURL`), status ("Wysłano ✓" / % / "W kolejce" / "Czeka na sieć" / "Za duży" / "Błąd" – "Spróbuj ponownie" (Sent ✓ / % / Queued / Waiting for network / Too large / Error – Try again)) and a remove button for failed ones. Files over the limit are rejected already by the browser, with a description.
- Offline: a warning bar "Brak internetu. Zdjęcia czekają w kolejce…" (No internet. Photos are waiting in the queue…); uploading resumes by itself after `online`.
- Done: "Dziękujemy, {imię}!" (Thank you, {name}!), "Wysłano N zdjęć do {organizerLabel}" (Sent N photos to {organizerLabel}), counter "N z {limit} możliwych z tego telefonu" (N of {limit} possible from this phone), "Dodaj kolejne zdjęcia" (Add more photos), "Dodaj skrót na ekran główny" (Add a shortcut to the home screen) (Android: `beforeinstallprompt`; iOS: short instructions "Udostępnij → Do ekranu początkowego" (Share → Add to Home Screen); the button is hidden when the app is already installed).
- Computer (≥ 640 px): two columns, drag and drop, QR code "Zdjęcia masz w telefonie?" (Are your photos on your phone?) (`GuestDesktop`).
- Errors: 404 → `GuestInvalid`, 410 → `GuestClosed` (with the event name), 503 → `GuestUnavailable` with "Spróbuj ponownie", 429 → a message in place of the button "Za dużo prób, odczekaj chwilę" (Too many attempts, wait a moment).

### 3.3 Organizer panel (mockups `PhotoEvents*`, `EventCreate*`, `EventDetail*`, `QrPoster`)

- List: tabs with counters, search (by name), cards: mosaic (cover photo or placeholder), status, name, date, number of photos and people, "Dysk Google" (Google Drive), note (auto-close / inactive link / "Zdjęcia zostają na Dysku" (Photos stay on Drive)), actions: QR, "Kopiuj link" (Copy link), "Szczegóły" (Details) / "Otwórz ponownie" (Reopen) / "Przywróć" (Restore). Empty state with 3 steps.
- Wizard: step 1 name (≤ 80, also the folder name), date, organizer label (≤ 60), greeting (≤ 500), cover (JPG/PNG ≤ 5 MB). Step 2 Cloud: list of clouds enabled on the backend (`GET /PhotoDrop/providers`) as radio buttons, with a status for each ("Połączono jako …" (Connected as …) / "Nie połączono · za darmo N GB" (Not connected · N GB free)), "Połącz" (Connect) (OAuth via redirect, back to step 2) and an "Instrukcja" (Guide) link → `/app/photo-drop/clouds?provider=…`. Below that, folder "Utwórz nowy" (Create new) (Google: `Mój dysk › FR-TECH Zbiórki › {nazwa}`, OneDrive/Dropbox: `Aplikacje › FR-TECH › {nazwa}`) or "Wybierz folder utworzony wcześniej przez FR-TECH" (Choose a folder created earlier by FR-TECH), free space, and at the end **"Test połączenia"** (Connection test): a "Testuj połączenie" button, a list of 7 steps with ✓ / ! / – and timing, a summary. **"Dalej: zasady" (Next: rules) is disabled until the test passes** (changing the cloud, account or folder resets the result). A failed test shows the cause in human terms and a link to the guide (`EventCreateTestFail`). Step 3 rules: manual / automatic closing (date and time, user's time zone, sent in UTC), guest name, per-person limit (50 / 100 / 200 / no limit), videos (off by default), PIN, notifications. Step 4: QR, link, "Kopiuj" (Copy), PNG/SVG, "Drukuj plakat" (Print poster), "Udostępnij" (Share) (Web Share API, fallback: copy), a tip. The wizard state is kept in the component. The event is created only after "Utwórz wydarzenie" (Create event) (a single `POST`).
- Details: header with status and folder path ("Otwórz na Dysku ↗" (Open on Drive ↗) → `storage.folder.webUrl`), status-dependent actions, banners (closed / archive / no Drive access), a "Udostępnij gościom" (Share with guests) card (QR greyed out with "Nieaktywny" (Inactive) when not active), statistics, "Ostatnio dodane" (Recently added) (thumbnails via the proxy § 4.5, only when active, author, time; "Wszystkie na Dysku Google ↗" (All on Google Drive ↗)), "Zasady" (Rules) + "Edytuj zasady" (Edit rules), "Najwięcej dodali" (Top contributors), "Usuń wydarzenie" (Delete event) (AlertDialog with typing the name).
- The "Zakończyć zbiórkę?" (End the collection?) dialog: radio "Zamknij" (Close) / "Zamknij i przenieś do archiwum" (Close and move to archive), information that the photos stay on Drive.
- **"Połączenie z chmurą" (Cloud connection) card** in the details: cloud, account, status ("Działa" / "Brak dostępu" / "Zakończone" (Working / No access / Ended)), last test, "Dostęp wygaśnie: przy zamknięciu (auto: {closesAt})" (Access expires: on closing (auto: {closesAt})), buttons "Testuj połączenie" (the same test, result in a snackbar + test date), "Połącz ponownie / zmień chmurę" (wizard step 2 in edit mode), "Instrukcja". After closing: "Dostęp do chmury usunięty…" (Cloud access removed…), "Otwórz folder w chmurze ↗".
- **How to connect a cloud** (`CloudGuide*`, guides only, no connecting): on the left a list of clouds (vertical tabs, `role="tablist"`), on the right the panel of the selected one: 3 tiles ("Potrzebujesz" / "Zdjęcia trafią do" / "FR-TECH ma dostęp do" (You need / Photos go to / FR-TECH has access to)), "Jak połączyć (w kroku 2 kreatora)" (How to connect (in step 2 of the wizard)) (6 steps for Google: … → back to the wizard → "Testuj połączenie"; 6 for OneDrive and Dropbox), "Co zobaczysz na ekranie zgody" (What you will see on the consent screen) (a diagram of the window), "Jak odłączyć" (How to disconnect), "Coś nie działa?" (Something not working?). Mobile: segments at the top, sections as an accordion (`<details>`). The guide content is in § 4.6 – texts verbatim from the canvas, in i18n files (not from the backend), so they are translated together with the UI.
- Poster: A5 portrait, printing via `@media print` (`@page { size: A5 }`), QR code as SVG (sharp in print), fixed light colors regardless of the theme (an exception, as on the palette board), short address under the code.
- The QR is generated by the **frontend** (library `qrcode`, MIT, error correction level `M`, logo mark in the center ≤ 15% of the area at level `Q`). The backend returns only `guestUrl`.

---

## 4. PhotoDrop architecture

### 4.1 Decision: a separate microservice and a separate database

- **New service `PhotoDrop`** (`microservices/PhotoDrop/PhotoDrop.{Api,Application,Core,Infrastructure,Contracts}`) following `.claude/skills/backend-architecture/NEW-SERVICE.md` (template: Notification). It has a single responsibility: events, cloud connections and receiving photos. It also has a different traffic profile from the rest: public, anonymous endpoints with a large number of requests at a wedding on a Saturday evening. It scales and deploys independently.
- **Its own database `MyAppPhotoDrop`**. Like every service (Identity, Mailer, Notification, ActionTokens), it has its own database on the shared Postgres server. In production it gets **a separate database user with permissions only to it**. Reason: the service holds encrypted Google tokens (the most sensitive data in the system), and isolation limits the impact of a leak from another service. A separate Postgres **instance** is not needed today, because it mainly gives resource isolation (backups, load). Consider it under heavy traffic (§ 9 D3). No other service reads this database: data only through the API or events.
- **Redis** (already in place): rate limits, OAuth state (`state`, 10 min), `summary` cache (60 s), short-lived Google access tokens (≤ 55 min, encrypted).
- **RabbitMQ / MassTransit** (already in place):
  - sends the existing `Notification.Contracts.SendUserNotification` (batched: "27 nowych zdjęć w »Wesele Ani i Tomka«" (27 new photos in "Ania and Tomek's Wedding"), at most once per hour per event; "Zbiórka zamknięta automatycznie" (Collection closed automatically); "Brak dostępu do Dysku Google"),
  - consumes `UserDeleted` from Identity (ADMIN-PANEL B7): deletes (and, per the rule, revokes) the `EventStorage` and `PendingConnection` tokens, the user's events and uploads. The consumer is idempotent.
- **No synchronous dependency** on other services in the guest path. The organizer's access to the module is checked through a JWT claim (`denied_modules` / role, ADMIN-PANEL § 2) and the flag from configuration. There is no call to Identity on every request.
- **Gateway**: route `PhotoDrop/{**catch-all}` → `PhotoDropCluster` (`appsettings.json` + `Development`), an entry in `apps/web/proxy.conf.json` (frontend). The Gateway body size limit does not concern photos (they go to Google), but set 1 MB for `PhotoDrop/**` except the cover (`/cover`: 6 MB).
- **Background jobs** (`BackgroundService` + `TimeProvider`, with a single-instance lock: `pg_try_advisory_lock`): every minute auto-closing after `closesAt`; every hour batched notifications; every 15 min cleanup of `pending` uploads older than 24 h (status `expired`; the file on Drive was not created, because Drive creates it only on completion); every 5 min deleting tokens of events closed > 30 min ago (`RevokeAfter`); every hour deleting unattached `PendingConnection` rows after 24 h; once a day a health test of the connections of active events (§ 4.7, without step 4).

### 4.2 Data model (`MyAppPhotoDrop`)

```
PendingConnection  Id, OwnerUserId (idx), Provider ('google'|'onedrive'|'dropbox'), AccountEmail, AccountSubject,
                   EncryptedRefreshToken, KeyId, Scopes, FolderId (null), FolderName, FolderWebUrl,
                   LastTest (jsonb null), LastTestOk (bool), CreatedAt, ExpiresAt (CreatedAt + 24 h)
                   -- connection from the wizard, before the event exists; unattached after 24 h → revoke (per the rule) + delete
EventStorage       EventId (PK, FK → PhotoEvent, 1:1), Provider, AccountEmail, AccountSubject,
                   EncryptedRefreshToken (bytea null – null after closing), KeyId, Scopes,
                   FolderId, FolderName, FolderWebUrl,
                   Status ('active'|'error'|'ended'), LastError, LastTestAt, LastTestOk,
                   ConnectedAt, EndedAt (null), RevokeAfter (null – ClosedAt + 30 min)
PhotoEvent         Id, OwnerUserId (idx), Name (80), EventDate (date null),
                   OrganizerLabel (60 null), Greeting (500 null), CoverDriveFileId (null),
                   Code (char(10), unique), CodeRotatedAt,
                   Status ('active'|'closed'|'archived'), ClosesAt (null), ClosedAt, ArchivedAt,
                   GuestNameMode ('optional'|'required'|'hidden'), PerDeviceLimit (int null),
                   AllowVideos (bool), MaxPhotoBytes (25 MiB), MaxVideoBytes (500 MiB),
                   PinHash (null), NotifyOwner (bool), LastNotifiedAt,
                   CreatedAt, UpdatedAt, RowVersion (xmin)
Upload             Id, EventId (FK, idx), DeviceId (Guid, idx with EventId), GuestName (60 null),
                   OriginalName (255), MimeType, DeclaredBytes (bigint), DriveFileId (null),
                   Status ('pending'|'done'|'rejected'|'expired'|'deleted'), RejectReason (null),
                   CreatedAt, CompletedAt
```

- **We do not store**: photo content, IP addresses, user agents, upload session URLs (we return them to the guest and forget them), guest e-mails.
- `GuestName` and `DeviceId` are guest data: deleted together with the event. On archiving they stay, because they are needed for statistics (§ 9 D6).
- Deleting an event: hard delete of the `PhotoEvent` + `Upload` rows (no soft delete; we keep nothing "just in case").

### 4.3 Clouds: abstraction and choice of upload method

The service code depends on the `IStorageProvider` interface (Core) with implementations in Infrastructure: `GoogleDriveProvider`, `OneDriveProvider`, `DropboxProvider`. Methods: `BuildAuthorizationUrl`, `ExchangeCode`, `Refresh`, `Revoke`, `EnsureEventFolder`, `ListOwnFolders`, `GetQuota`, `BeginUpload` (returns `DirectUpload { url, method, headers, chunkSize }` or `ProxyUpload`), `ProxyChunk` (for variant B), `VerifyUpload`, `Delete`, `GetThumbnail`. Enabled clouds come from configuration (`PhotoDrop:Providers:{Google|OneDrive|Dropbox}:Enabled`), and `GET /PhotoDrop/providers` returns `[{ key, name, enabled, freeQuotaHint }]`. The UI shows only enabled ones (no "Wkrótce" (Coming soon)).

| | Google Drive | Microsoft OneDrive | Dropbox |
|---|---|---|---|
| Permission | `https://www.googleapis.com/auth/drive.file` (+ `openid email`) | delegated `Files.ReadWrite.AppFolder`, `offline_access`, `User.Read` | an **App folder** type app; scopes `files.content.write`, `files.content.read`, `files.metadata.read`, `account_info.read` |
| Access scope | per file: only files and folders created by FR-TECH | **one folder**: `Aplikacje/FR-TECH` (`/me/drive/special/approot`) | **one folder**: `Aplikacje/FR-TECH` (API paths are relative to it) |
| Event folder | `FR-TECH Zbiórki/{nazwa}` in My Drive (created by us) | `approot/{nazwa}` | `/{nazwa}` in the app folder |
| Upload | **direct** (A): resumable session, session URL without a token, valid for a week | **via the server** (B): Microsoft announced that from 1.04.2027 the `uploadUrl` from `createUploadSession` will not work without a token on every chunk of the file, so it cannot be given to the guest. 10 MiB chunks (a multiple of 320 KiB) streamed in memory | **direct** (A): `files/get_temporary_upload_link` (single-use, valid for at most 4 h) for files ≤ 150 MB; larger ones (videos) via the server `upload_session/*` |
| Verification after upload | `files.get` (size, mimeType, md5Checksum, parents) | `GET driveItem` (size, file.mimeType, hashes, parentReference) | `files/get_metadata` (size, content_hash, path) |
| Disconnecting (revoke) | `https://oauth2.googleapis.com/revoke` | no revoke endpoint for personal accounts: we delete the token on our side and direct the user to the Microsoft account settings (guide) | `auth/token/revoke` |
| Configuration on the FR-TECH side | Google Cloud: project, Drive API, External consent screen, Web OAuth client | Microsoft Entra: app registration "accounts in any directory + personal Microsoft accounts", Web platform, redirect, client secret, delegated permissions as above | Dropbox App Console: "Scoped access", "App folder", folder name FR-TECH, scopes as above, redirect, PKCE, `token_access_type=offline` |

Common: OAuth 2.0 Authorization Code with server-side PKCE, `state` in Redis (10 min, bound to the userId), after the code exchange **a check of the granted scopes** (a broader or different scope → rejection, 400 `SCOPE_MISMATCH`), encrypted refresh token (§ 6). Redirects: `https://{domena}/PhotoDrop/connections/{provider}/callback` (+ `http://localhost:4200/...` in dev). Secrets in `PHOTODROP_SETTINGS`: `Providers:Google:{ClientId,ClientSecret}`, `Providers:OneDrive:{ClientId,ClientSecret}`, `Providers:Dropbox:{AppKey,AppSecret}`, `TokenEncryption:Keys`, `PublicBaseUrl`, `AppOrigin`.

Rollout order: Google (B2) → Dropbox (B2b) → OneDrive (B2c, requires variant B, i.e. streaming in PhotoDrop). Each cloud is enabled with a configuration flag only after an end-to-end test.

### 4.3a Google details (verified in the Google documentation, 2026-12-06)

- **OAuth scope: only `https://www.googleapis.com/auth/drive.file`** (+ `openid`, `email` to show the account). Google describes it as a non-sensitive scope with per-file access and recommends it instead of the full `drive`, which is a `restricted` scope. An app with `drive.file` sees and changes **only the files and folders it created itself** (or that the user pointed it to in Google Picker). **We do not use the Picker**: FR-TECH creates the event folder and every file in it. Access therefore covers exactly the photos from the collections and their folders, and not, e.g., files the organizer adds to that folder themselves.
- This is a stronger restriction than "one directory": Google has no "folder X only" scope, and per file means that the rest of Drive is invisible and untouchable for us. On the consent screen Google will show something like "Wyświetlanie, edytowanie, tworzenie i usuwanie tylko tych plików z Dysku Google, których używasz w tej aplikacji" (See, edit, create and delete only the specific Google Drive files you use with this app).
- Flow: OAuth 2.0 Authorization Code with server-side PKCE. `POST /PhotoDrop/connections/google/start` returns `authorizationUrl` (`access_type=offline`, `prompt=consent`, `include_granted_scopes=false`, `state` = random 32 B bound to the userId in Redis for 10 min). `GET /PhotoDrop/connections/google/callback` exchanges the code, checks `state` and that `scope` contains **only** `drive.file` (otherwise 400 `SCOPE_MISMATCH`), saves a `PendingConnection` and redirects to `returnTo` (e.g. `/app/photo-drop/new?step=2&pendingConnectionId=…`, or `?error=…`).
- **Google Cloud (to be done manually by the owner, STATUS "Do zrobienia" (To do))**: project, Drive API enabled, "External" consent screen with the FR-TECH name, logo, domain, links to the privacy policy and terms of service (the pages must exist), a "Web" OAuth client with the redirect `https://{domena}/PhotoDrop/connections/google/callback` (+ `http://localhost:4200/...` in dev). Non-sensitive scopes require only basic brand verification. In "Testing" mode it works only for added testers. Secrets: see § 4.3 (`PHOTODROP_SETTINGS`).
- **Revocation with a per-event connection – Google caveat**: `oauth2.googleapis.com/revoke` revokes the whole grant (all tokens of this app for this account), so it would break other active events on the same Google account. Rule: on closing **we always delete the token on our side**, and call revoke at the provider only when no other active event of this owner uses the same account (`provider` + `accountSubject`). The same for Dropbox (carefully, although there revoke applies to the token). OneDrive: deletion only.
- **Upload (variant A, recommended, § 9 D1)**: Drive API resumable upload (`uploadType=resumable`). The backend initiates the session with the owner's token, and the guest's browser sends the bytes directly to the returned session URL. According to the Drive documentation, the session URL expires after a week. The backend initiates the session with the header `Origin: {AppOrigin}`, so that the browser can do the PUT (CORS). **SPIKE B-0** confirms this in practice (PUT from the browser, reading the response with `id`, resuming with the query `Content-Range: bytes */{size}`) before building the rest. If CORS does not work, we switch to variant B.

### 4.4 Flow of a single photo (variant A – Google; Dropbox analogously with `get_temporary_upload_link`, OneDrive via the server § 4.4a)

1. The **browser** checks the type (extension + `file.type`), size and the device limit. HEIC is sent without conversion.
2. `POST /PhotoDrop/public/events/{code}/uploads` `{ fileName, mimeType, size, deviceId, guestName?, pinToken? }`. The backend checks: event active, connection active, type on the allowlist (`image/jpeg|png|heic|heif|webp`, with videos `video/mp4|quicktime`), size ≤ limit, device limit (`count(Upload where EventId, DeviceId, Status in pending|done)`), PIN token, rate limits.
3. The backend refreshes the access token if needed and calls `POST https://www.googleapis.com/upload/drive/v3/files?uploadType=resumable` with metadata `{ name: "{yyyyMMdd-HHmmss}_{guest|Gosc}_{n}.{ext}", parents: [DriveFolderId], appProperties: { frtech: "1", eventId, uploadId } }` and headers `X-Upload-Content-Type`, `X-Upload-Content-Length`, `Origin`. It saves `Upload(pending)` and returns `{ uploadId, uploadUrl, chunkSize: 8388608 }`. **The session URL is neither logged nor stored.** The file name from the guest is trimmed and sanitized (no paths or control characters), and only the extension goes into the name on Drive.
4. The **browser** PUTs 8 MiB chunks (a multiple of 256 KiB) directly to Google. After a disconnect it checks the status and resumes.
5. `POST /PhotoDrop/public/events/{code}/uploads/{uploadId}/complete` `{ deviceId }`. The backend finds the file by `appProperties` (`files.list q="appProperties has { key='uploadId' and value='…' }"`, it does not trust the `id` from the client) and fetches `id,size,mimeType,md5Checksum,parents`. It **rejects and deletes** the file when the parent ≠ the event folder, the size ≠ the declared size, or the type is not on the list. Result: `done` → 200 `{ status, uploadedCount, remaining }`, `rejected` → 422 `UPLOAD_REJECTED`.
6. The counter for the batched notification increases, and the `summary` cache is invalidated.

### 4.4a Upload via the server (variant B – OneDrive, large Dropbox files, optionally everything)

- `POST …/uploads` returns `{ uploadId, mode: "proxy", chunkSize }` instead of `uploadUrl`.
- The browser sends chunks: `PUT /PhotoDrop/public/events/{code}/uploads/{uploadId}/chunks?offset={n}` (`application/octet-stream`, max `chunkSize`, header `X-Device-Id`).
- The service **streams** the chunk to the cloud (`HttpClient` with `StreamContent` from the request body), without buffering to disk and without holding the whole file in memory. Kestrel: `MaxRequestBodySize` = chunk size + margin, `MinRequestBodyDataRate` lenient for weak networks. The Gateway must pass bodies up to 12 MiB on this path and not buffer them (`YARP` streams by default).
- First chunk: the service checks the file signature (magic bytes JPEG/PNG/HEIC/WebP/MP4/MOV) and aborts on a mismatch with the declaration. This is an advantage of variant B.
- Resuming: `GET …/uploads/{uploadId}` → `{ receivedBytes }` (we ask the cloud for the session state; we do not keep it locally).
- Nothing from the content goes into logs (we log only `uploadId`, chunk size, time, result).

### 4.7 Connection test (mockups `EventCreateTest`, `EventCreateTestFail`, card in `EventDetail`)

Goal: before sharing the code, the organizer knows that the guests' photos will reach their cloud ("robi wszystko świadomie" (does everything knowingly)). The test uses **the same path as the guest**, including the upload from the browser.

1. `POST /PhotoDrop/pending-connections/{id}/test` (wizard) or `POST /PhotoDrop/events/{id}/storage/test` (details) → the server performs steps 1–3 and 6–7 itself, and for step 4 returns `{ testId, browserUpload: { mode, uploadUrl?, method, headers, size } }`.
2. The browser sends a generated test image (40 KB, PNG from a canvas) exactly as the guest will (direct or proxy), with a 20 s timeout.
3. `POST …/test/{testId}/complete` → the server verifies (step 5), deletes both test files (step 6) and returns the result.

| # | Step (`key`) | What it does | Error → message |
|---|---|---|---|
| 1 | `auth` | refreshes the token, checks the scopes (only `drive.file` / `Files.ReadWrite.AppFolder` / App folder) and the account | `TOKEN_INVALID` → "Połącz ponownie" (Reconnect); `SCOPE_MISMATCH` |
| 2 | `folder` | creates / finds the event folder | `FOLDER_FAILED`, `ADMIN_POLICY` |
| 3 | `serverWrite` | writes `_test-fr-tech.txt` (1 KB) | `STORAGE_FULL`, `WRITE_FAILED` |
| 4 | `browserUpload` | upload from the browser like a guest | `BROWSER_BLOCKED` (CORS, blocker, corporate network) |
| 5 | `verify` | size + checksum + parent | `VERIFY_FAILED` |
| 6 | `cleanup` | deletes the test files | `CLEANUP_FAILED` (a warning, not an error) |
| 7 | `quota` | free space, estimate "ok. N zdjęć" (approx. N photos) (4 MB/photo) | < 1 GB → warning `LOW_SPACE` |

Result: `{ ok, testedAt, steps: [{ key, status: "ok"\|"warn"\|"fail"\|"skipped", message, durationMs }] }`, saved as `LastTest`. `ok` = no step is `fail`. The wizard requires `ok` for the connection it creates the event with (the backend too: `POST /events` with an untested connection → 409 `CONNECTION_NOT_TESTED`). Limit: 6 tests / 10 min / user (429). The server repeats steps 1, 3, 5–7 automatically once a day for active events (connection health); step 4 only on request.

### 4.5 Thumbnails and cover without storage

- Thumbnails in the panel: `GET /PhotoDrop/events/{id}/uploads/{uploadId}/thumbnail` (owner only). The service fetches `thumbnailLink` from Drive and streams the image with the owner's token: without saving to disk, `Cache-Control: private, no-store`. If Google does not provide a thumbnail, the frontend shows a placeholder. Performance: max 12 thumbnails per view, max 4 in parallel.
- Cover: stored **on the organizer's Drive** in the event folder (`_okladka.jpg`, created by FR-TECH). The guest gets it through `GET /PhotoDrop/public/events/{code}/cover` (stream, `Cache-Control: public, max-age=300`, only when the event is active).

### 4.6 Guides for the organizer per cloud (mockups `CloudGuide*`)

The full texts are on the canvas (PL). Below is the skeleton, which must match the backend:

| | Google Drive | OneDrive | Dropbox |
|---|---|---|---|
| You need | a Google account (personal or Workspace), 15 GB free | a Microsoft account, 5 GB free; Microsoft 365 depends on the administrator | a Dropbox account, Basic 2 GB |
| Photos go to | "Mój dysk › FR-TECH Zbiórki › {wydarzenie}" | "Aplikacje › FR-TECH › {wydarzenie}" | "Aplikacje › FR-TECH › {wydarzenie}" |
| FR-TECH has access to | only files and folders created by FR-TECH | only the Aplikacje › FR-TECH folder | only the Aplikacje › FR-TECH folder |
| Steps | Connect → choose the account → check the name "FR-TECH" → Allow → return | Connect → sign in → check the name and publisher → Yes/Accept → return (do not move or rename the folder) | Connect → sign in → check the name → Allow → return |
| Disconnecting outside FR-TECH | Google Account › Security › third-party app connections | Microsoft account › Privacy › apps with access | Dropbox › Settings › Connected apps |
| Typical problems (with codes) | Workspace administrator block (`ADMIN_POLICY`), no space (`STORAGE_FULL`), access revoked (`STORAGE_UNAVAILABLE`) | administrator consent required (`ADMIN_CONSENT_REQUIRED`), slower uploading (via the server) | no space on Basic (`STORAGE_FULL`), files > 150 MB uploaded in parts, team account block |

- The FR-TECH name and logo on the consent screens must be set in the Google, Microsoft and Dropbox consoles exactly as in the guide. The guide tells the user to stop if the name is different (phishing protection).
- Menu paths in the settings of external accounts may change: check them manually before the release and fix the texts (task F3).
- The error screen after returning from OAuth (`?error=`) shows the message from the table and a link to the guide of that cloud.

---

## 5. PhotoDrop API contract (proposal)

Error format as in the whole system: `{ code, reason }`, validation 400 `VALIDATION_FAILED` with `errors`; `reason` by `Accept-Language` (PL/EN, `PhotoDropMessages.resx`). JSON camelCase, dates UTC ISO 8601.

### 5.1 Organizer (policy: signed in + access to the `photo-drop` module; someone else's event → 404)

| Method | Path | Request | Response |
|---|---|---|---|
| GET | `/PhotoDrop/summary` | – | `PhotoDropSummaryDto` (§ 2.3) |
| GET | `/PhotoDrop/providers` | – | `[{ key: "google"\|"onedrive"\|"dropbox", name, enabled, freeQuotaHint }]` |
| POST | `/PhotoDrop/connections/{provider}/start` | `{ returnTo?, eventId? }` (`returnTo` only `/app/photo-drop…`; `eventId` = reconnecting an existing event) | `{ authorizationUrl }`; disabled cloud → 404 `PROVIDER_DISABLED` |
| GET | `/PhotoDrop/connections/{provider}/callback` | query `code`, `state` | creates a `PendingConnection`; 302 to `returnTo?pendingConnectionId=…` (or `?error=SCOPE_MISMATCH\|ACCESS_DENIED\|ADMIN_CONSENT_REQUIRED\|OAUTH_FAILED`) |
| GET | `/PhotoDrop/pending-connections/{id}` | – | `{ id, provider, accountEmail, folder?, lastTest?, expiresAt }` |
| PUT | `/PhotoDrop/pending-connections/{id}/folder` | `{ mode: "new"\|"existing", folderId?, name }` | as above (resets `lastTest`) |
| POST | `/PhotoDrop/pending-connections/{id}/test` + `/test/{testId}/complete` | – | § 4.7 |
| DELETE | `/PhotoDrop/pending-connections/{id}` | – | 204 (abandoning the wizard / changing the cloud) |
| GET | `/PhotoDrop/pending-connections/{id}/folders` | – | `[{ id, name, createdAt }]` – folders created by FR-TECH |
| GET | `/PhotoDrop/pending-connections/{id}/quota` | – | `{ usedBytes, limitBytes \| null }` |
| PUT | `/PhotoDrop/events/{id}/storage` | `{ pendingConnectionId }` (tested) | `PhotoEventDto`; old token deleted per the revoke rule; 409 `CONNECTION_NOT_TESTED` |
| POST | `/PhotoDrop/events/{id}/storage/test` + `/test/{testId}/complete` | – | § 4.7 |
| GET | `/PhotoDrop/events` | `status` = `active\|closed\|archived`, `query?`, `cursor?`, `limit?` (20) | `{ items: PhotoEventListItemDto[], nextCursor, counts: { active, closed, archived } }` |
| POST | `/PhotoDrop/events` | `CreatePhotoEventRequest` | 201 `PhotoEventDto` (folder created on Drive) |
| GET | `/PhotoDrop/events/{id}` | – | `PhotoEventDto` |
| PUT | `/PhotoDrop/events/{id}` | like create without `pendingConnectionId` | `PhotoEventDto`; archived → 409 `EVENT_ARCHIVED` |
| POST | `/PhotoDrop/events/{id}/close` | `{ archive: bool }` | `PhotoEventDto` |
| POST | `/PhotoDrop/events/{id}/reopen` | `{ pendingConnectionId, closesAt?: string \| null }` | `PhotoEventDto`; 400 `CLOSES_AT_IN_PAST`; 409 `CONNECTION_NOT_TESTED` |
| POST | `/PhotoDrop/events/{id}/archive` / `restore` | – | `PhotoEventDto` |
| POST | `/PhotoDrop/events/{id}/rotate-code` | – | `PhotoEventDto` (new `code`, `guestUrl`) |
| PUT / DELETE | `/PhotoDrop/events/{id}/cover` | `multipart/form-data` (JPG/PNG ≤ 5 MB) | `PhotoEventDto` |
| DELETE | `/PhotoDrop/events/{id}` | – | 204 (data in FR-TECH; Drive unchanged) |
| GET | `/PhotoDrop/events/{id}/uploads` | `cursor?`, `limit?` (24) | `{ items: UploadDto[], nextCursor }` |
| GET | `/PhotoDrop/events/{id}/uploads/{uploadId}/thumbnail` | – | `image/*` (stream) |
| DELETE | `/PhotoDrop/events/{id}/uploads/{uploadId}` | – | 204 (deletes the file from Drive, status `deleted`) |
| GET | `/PhotoDrop/events/{id}/stats` | – | `{ photos, videos, guests, bytes, lastUploadAt, topGuests: [{ name \| null, count }] }` |

```
CreatePhotoEventRequest { name, eventDate?, organizerLabel?, greeting?, pendingConnectionId, // tested, folder already set
                          rules: { closesAt?, guestNameMode, perDeviceLimit?, allowVideos,
                                   pin?: string (4–6 digits) | null, notifyOwner } }
PhotoEventDto           { id, name, eventDate, organizerLabel, greeting, hasCover,
                          status, closesAt, closedAt, archivedAt, code, guestUrl,
                          storage: { provider, accountEmail, status: "active" | "error" | "ended", folder: { id, name, webUrl },
                                     lastTestAt, lastTestOk, endsAt | null },
                          rules: { closesAt, guestNameMode, perDeviceLimit, allowVideos, requiresPin, notifyOwner },
                          stats: { photos, guests, bytes, lastUploadAt }, createdAt }
PhotoEventListItemDto   { id, name, eventDate, status, storageStatus: "active" | "error" | "ended", provider, closesAt, closedAt,
                          photos, guests, code, guestUrl, hasCover }
UploadDto               { id, guestName, mimeType, bytes, status, createdAt, driveWebViewLink }
```

### 5.2 Guest (anonymous, rate limits)

| Method | Path | Request | Response |
|---|---|---|---|
| GET | `/PhotoDrop/public/events/{code}` | – | 200 `GuestEventDto`; 404 `EVENT_NOT_FOUND`; 410 `EVENT_CLOSED` `{ code, reason, eventName }`; 503 `STORAGE_UNAVAILABLE` `{ eventName }` |
| GET | `/PhotoDrop/public/events/{code}/cover` | – | `image/*` |
| POST | `/PhotoDrop/public/events/{code}/pin` | `{ pin, deviceId }` | `{ pinToken, expiresAt }` (HMAC, 12 h, bound to eventId + deviceId); 401 `INVALID_PIN` `{ attemptsLeft }`; 429 `TOO_MANY_ATTEMPTS` + `Retry-After` |
| GET | `/PhotoDrop/public/events/{code}/devices/{deviceId}` | – | `{ uploadedCount, remaining \| null }` |
| POST | `/PhotoDrop/public/events/{code}/uploads` | `{ fileName, mimeType, size, deviceId, guestName?, pinToken? }` | 201 `{ uploadId, mode: "direct"\|"proxy", uploadUrl?, method?, headers?, chunkSize }` (direct: PUT in chunks to `uploadUrl` – Google; one POST of the whole file – Dropbox; proxy: § 4.4a); 400 `FILE_TYPE_NOT_ALLOWED`, `FILE_TOO_LARGE`, `GUEST_NAME_REQUIRED`; 401 `PIN_REQUIRED`; 403 `DEVICE_LIMIT_REACHED`; 410; 429; 503 |
| POST | `/PhotoDrop/public/events/{code}/uploads/{uploadId}/complete` | `{ deviceId }` | 200 `{ status: "done", uploadedCount, remaining }`; 409 `UPLOAD_NOT_FINISHED` (the file does not exist on Drive yet); 422 `UPLOAD_REJECTED` `{ reason }` |
| POST | `/PhotoDrop/public/events/{code}/uploads/{uploadId}/abort` | `{ deviceId }` | 204 |

```
GuestEventDto { name, eventDate, organizerLabel, greeting, hasCover, guestNameMode, requiresPin,
                limits: { perDevice: int | null, maxPhotoBytes, maxVideoBytes | null, accept: string[] },
                closesAt }
```

- `deviceId`: a random UUID v4 generated by the browser and kept in `localStorage` (`fr-photodrop-device`). It does not identify a person; it serves only for the limit. Clearing the browser data resets the limit. We accept this, because the limit protects against accidentally flooding the Drive, not against an attack (rate limits protect against attacks).
- **Rate limits** (ASP.NET `RateLimiter`, counter in Redis by IP and by `code`): `GET public/events` 60/min/IP; `uploads` 120/min/IP and 2000/h/event; `pin` 5 attempts / 15 min / (IP + deviceId); unknown codes 20/min/IP (makes guessing harder). Exceeding → 429 + `Retry-After`.
- The Gateway passes the real IP (`X-Forwarded-For`, `ForwardedHeaders` with a trusted proxy). Without it, per-IP limits make no sense.

---

## 6. Security (verified 2026-12-06; artboard `Security`)

### 6.1 User requirements and how we meet them

| Requirement | Solution | Confidence |
|---|---|---|
| The system has only write and read access in its own directory, not in the whole cloud | Google: `drive.file` – per file, only files and folders created by FR-TECH, no Picker. OneDrive: `Files.ReadWrite.AppFolder` – exactly one folder `Aplikacje/FR-TECH`. Dropbox: an "App folder" app – exactly one folder `Aplikacje/FR-TECH`. After connecting we check the granted scopes (`SCOPE_MISMATCH`) | confirmed in the Google and Microsoft documentation; Dropbox – app type from the documentation, to be confirmed in a spike |
| Photos are not stored anywhere outside the organizer's cloud | Google and Dropbox (≤ 150 MB): bytes from the browser straight to the cloud. OneDrive and large files: a stream through PhotoDrop in memory, without saving to disk, without logging content. The server does not see the content. Thumbnails and the cover are streamed with `no-store`. No tables, queues or files with content. The service worker does not cache the PhotoDrop API or `googleapis.com` | architecture; requires SPIKE B-0 (CORS) |
| Access not permanent | Per-event connection; token deleted (and revoked per the rule in § 4.3a) after closing + 30 min; unused wizard connections deleted after 24 h | design |
| Informed connection | mandatory test (§ 4.7) before creating the event, repeatable in the details; daily health check | design |
| Secure tokens | Refresh token encrypted with AES-256-GCM (key in the `PHOTODROP_SETTINGS` secret, rotation via `KeyId`), only in the PhotoDrop database (separate DB user), never in API responses, logs or the browser. Access token only in memory/Redis ≤ 55 min. Revoke on disconnect and account deletion | design |

### 6.2 Threat model (summary)

| Threat | Protection |
|---|---|
| Guessing event codes | a 10-character code from the Crockford base32 alphabet (32^10 ≈ 2^50), generated with `RandomNumberGenerator`, a limit on unknown codes per IP, optional PIN, "Wygeneruj nowy link" (Generate a new link) |
| Intercepted upload session URL | works only for one file of the declared size and type, in the event folder, for at most a week (Google limit). HTTPS only, not logged. Check after `complete` (size, type, parent) |
| Flooding the organizer's Drive | per-device limit, per-event hourly limit, file size, auto-close, the organizer can close and delete files |
| Malicious file with a fake type | type allowlist, type check from Google metadata after upload. In variant A the content is not scanned by us: **a deliberate limitation** (variant B fixes this, § 9 D1). We do not display photos publicly, so there is no XSS risk on our side |
| CSRF / OAuth connection hijacking | `state` + PKCE, `state` bound to the userId, single-use, 10 min; `returnTo` only from a path allowlist |
| PhotoDrop database leak | tokens encrypted with a key from outside the database, no photo content, minimum guest data |
| Another user reads someone else's events | every query filtered by `OwnerUserId` from the JWT, someone else's id → 404 (not 403) |
| PIN abuse | PBKDF2-SHA256 hash (100k iterations, salt), 5 attempts / 15 min, `pinToken` HMAC bound to the event and device |
| Guest privacy (GDPR) | no accounts or e-mails, name optional, IP only in the limiter (TTL), deletion with the event; information at upload + links to the terms of service and the policy (to be extended with a "Zbiórka zdjęć" chapter: who is the data controller – the organizer; FR-TECH as the data processor) |
| Location in photos (EXIF GPS) | stays by default (as with an ordinary file upload). Removal requires variant B or processing in the browser (§ 9 D2) |
| Google Workspace accounts with an app block | a clear message on `admin_policy_enforced` / `access_denied` |

### 6.3 What exactly the organizer will see at Google

The Google consent screen with the FR-TECH name and logo and a single Drive permission (only files used in this app). Access ends by itself when the event is closed; the organizer can also revoke it in the Google account settings ("Aplikacje innych firm" (Third-party apps)). We detect disconnection on the Google side at the next token refresh (`invalid_grant`), and the event then moves to `EventStorage.Status = error`.

---

## 7. PhotoDrop frontend

Conventions from `.claude/notes/DESIGN-SYNC.md` and `frontend/.claude/CLAUDE.md` (Transloco, Signal Forms + Zod Mini, ZardUI, tokens, `apiErrorInterceptor`, a guard on every route, tests).

- **Libraries** (`scope:photo-drop`): `libs/photo-drop/data-access` (`PhotoDropApi`, `PhotoDropPublicApi`, Zod schemas **only from the entry in "Contract changes" (Contract changes)**, before that a mock in `apps/web-e2e/src/support/photo-drop-mock.ts`), `libs/photo-drop/feature-owner` (list, wizard, details, poster, dashboard tile), `libs/photo-drop/feature-guest` (the `/e/:code` page, upload engine), `libs/photo-drop/ui` (event card, QR, wizard steps, upload list item), `libs/photo-drop/util-upload` (queue, resuming, pure functions with tests).
- **Routes**: owner as children of `/app` with `moduleGuard('photo-drop')` (flag `photoDrop` + `deniedModules`, ADMIN-PANEL F1); guest `/e/:code` with `publicGuard`, lazy-loaded, **without** fetching the dashboard. Initialization from § 4.8 SPEC on this route: `IsAuthorized` is not needed by the guest, so do not block the splash when it fails.
- **Flag**: `photoDrop` in `FeatureFlagsConfiguration` (backend) and `FeatureFlagMap` (frontend, default `false` when the backend is missing). The `photo-drop` key in the allowed `deniedModules` list (ADMIN-PANEL § 2 and § 3.2: validation of `PUT …/modules`) and in the admin panel "Dostęp do modułów" (Module access).
- **Guest upload engine** (`util-upload`):
  - queue in IndexedDB (record: the file as a `Blob`, `uploadId`, `uploadUrl`, offset). Files stay **only on the guest's device** and are deleted after `done`, `rejected` or "Usuń z listy" (Remove from list),
  - 2 files in parallel, 8 MiB chunks, retrying with exponential backoff (1, 2, 4, 8, 16 s, then stop and "Spróbuj ponownie"), resuming by querying the session state,
  - `navigator.onLine` + the `online`/`offline` events drive the queue. Background Sync does not work on iOS, hence the message "Nie zamykaj strony" (Do not close the page),
  - `navigator.wakeLock` (when available) during uploading,
  - after `complete`, the counter from the response replaces the local one.
- **Service worker** (`apps/web/ngsw-config.json`): `/PhotoDrop/**` and `https://www.googleapis.com/**` **must not** end up in cached `dataGroups`. Add a configuration test. Manifest unchanged (the app's `start_url`). "Dodaj skrót" (Add shortcut) on the guest page opens the app at `/e/:code` through a URL parameter (`?source=pwa`).
- **QR and poster**: `qrcode` (MIT) to SVG and PNG (`toDataURL`, 1024 px). File name `zbiorka-{slug-nazwy}-qr.png`. The poster is a separate route with `@media print`.
- **Sharing**: `navigator.share({ title, text: 'Dodaj zdjęcia z wydarzenia…', url })` with the fallback "Kopiuj link" + snackbar "Skopiowano link" (Link copied).
- **Capacitor (mobile app)**: the organizer uses it like the web. Google OAuth in a native app requires an external browser (Google blocks WebView): `@capacitor/browser` + return through a deep link. Until that is implemented, the "Połącz z Dyskiem Google" (Connect to Google Drive) button in the native app opens the system browser with the message "Dokończ łączenie w przeglądarce i wróć do aplikacji" (Finish connecting in the browser and return to the app).
- PL/EN texts verbatim from the canvas.

---

## 8. Order of work (tickets)

Backend (B), frontend (F). The frontend can start the screens on mocks right away, but does the integration after the B status is done.

| # | Task | Depends on |
|---|---|---|
| F0 | Sidebar: removal of 5 empty modules, module registry (§ 1) | – |
| B-D1 | Identity: `DashboardLayouts` + `GET/PUT /Identity/Dashboard` (§ 2.2) | – |
| F-D1 | `ui-tile-grid` (grid, drag, resize, `place`/`findSpot`/`deriveMobile` + tests) | F0 |
| F-D2 | dashboard: tiles, pins in the sidebar, "Dodaj kafelek", empty state, mobile, saving and cache | F-D1, B-D1 (mock earlier) |
| B-0 | **SPIKE**: resumable upload from the browser to Drive (CORS with `Origin`, reading `id`, resuming), `drive.file` + a folder created by the app, `thumbnailLink` via the proxy; Dropbox `get_temporary_upload_link` from the browser (CORS, size limit); OneDrive `approot` + streaming via the server. Result to HANDOFF → confirms the variants per cloud | Google / Microsoft / Dropbox developer accounts (manual) |
| B1 | PhotoDrop service skeleton per NEW-SERVICE.md (database `MyAppPhotoDrop`, Gateway, Dockerfile, CI, `PHOTODROP_SETTINGS`), flag `photoDrop`, key `photo-drop` in `deniedModules` | – |
| B2 | `IStorageProvider` + Google connection: OAuth + PKCE, `PendingConnection` → `EventStorage`, token encryption, refreshing, revoke rule, **connection test** (§ 4.7), `providers` | B1, B-0 |
| B2b | Dropbox: App folder app, OAuth, `get_temporary_upload_link` (≤ 150 MB), `upload_session` via the server for larger files | B2, B4 |
| B2c | OneDrive: Entra registration, OAuth, `approot`, upload via the server (§ 4.4a) | B2, B4 |
| B3 | events: CRUD, folder on Drive, life cycle, `rotate-code`, cover, `summary`, `stats` | B2 |
| B4 | guest: `public/events`, PIN, `uploads` → `complete` → `abort`, verification after upload, rate limits | B3 |
| B5 | background jobs (auto-close, **deleting tokens after closing + 30 min**, deleting unattached `PendingConnection` rows after 24 h, upload cleanup, daily health test) + `SendUserNotification` notifications + `UserDeleted` consumer | B3 |
| B6 | thumbnails via the proxy, file deletion | B3 |
| F1 | `data-access` + e2e mocks, routes, `moduleGuard`, module tile on the dashboard | F0, B1 (mock earlier) |
| F2 | event list + empty state | F1, B3 |
| F3 | wizard (4 steps, cloud choice, OAuth returning to step 2 with `pendingConnectionId`, folder, **connection test with an upload from the browser**, "Dalej" (Next) blocked without a successful test), "Jak połączyć chmurę" with guides per cloud (desktop + mobile), QR, poster, sharing | F1, B2, B3 |
| F4 | details, "Połączenie z chmurą" card (test, reconnect), close / archive / reopen (through connection + test) / restore / new link / delete, banners, thumbnails (active only), deleting a single photo (menu on the thumbnail, AlertDialog "Usunąć z Dysku?" (Delete from Drive?)) | F2, B3, B6 |
| F5 | guest page + upload engine (IndexedDB, resuming, offline), PIN, error states, desktop | F1, B4 |
| F6 | organizer mobile views + PWA (shortcut, `ngsw` without API cache) + review at 390/768/1440 in both themes | F2–F5 |

After each stage the backend adds an entry to "Contract changes" and the B status, and the frontend ticks off F (HANDOFF rules). Manually, outside the code (STATUS "Do zrobienia"): Google Cloud project and consent screen, app registration in Microsoft Entra, app in the Dropbox App Console (FR-TECH names and logo matching the guides), the `PHOTODROP_SETTINGS` secret, production database and user, deploy entry, a "Zbiórka zdjęć" chapter in the terms of service and privacy policy.

### Tests that must be written

- Backend: connection test (every step in an error state, cleanup after a failure, `CONNECTION_NOT_TESTED`), revoke rule (two active events on the same Google account – closing one does not break the other), token deletion after closing + 30 min and `PendingConnection` expiry; dashboard layout validation (overlapping, bounds, duplicates, 409 with an old `version`); event life cycle (all transitions + disallowed ones); `closesAt` through `TimeProvider`; device limits and PIN (5 attempts, expiry); `complete` rejects a wrong size, type and parent and deletes the file (fake `IStorageProvider` per cloud); `SCOPE_MISMATCH`; tokens never in responses (DTO serialization test); someone else's event → 404; `UserDeleted` consumer idempotent; code generator (length, alphabet, uniqueness).
- Frontend: `place`/`findSpot`/`deriveMobile` (cascading collisions, bounds, mobile mode); the ⋯ menu from the keyboard and `aria-live` messages; sidebar pin ↔ dashboard (one state); empty state; upload engine (resuming after an interruption, offline → online, rejecting a too-large file, device limit); routes and guards in `app.routes.spec.ts` (`/e/:code` public, owner behind `moduleGuard`); e2e: creating an event on a mock, uploading a photo to the Google mock, closing → guest page "Zbiórka zakończona".

---

## 9. Decisions to be made (the first option applies by default)

| # | Question | Default | Alternative |
|---|---|---|---|
| D1 | How to upload files? | **A where the cloud allows it** (Google, Dropbox ≤ 150 MB), **B for OneDrive** (Microsoft requirement from 1.04.2027) and large Dropbox files | B for everything: uniform code, file signature checking and possible EXIF removal; at the cost of transfer and server load |
| D2 | GPS location in photos | stays | removal (requires B or processing in the browser with quality loss) |
| D3 | Database | separate database `MyAppPhotoDrop` + separate DB user on the shared server | separate Postgres instance (under heavy traffic) |
| D4 | Videos | disabled by default, the organizer enables them (≤ 500 MB) | no videos at all in the MVP |
| D5 | Which clouds | Google, Dropbox, OneDrive – in this order, each enabled by configuration after a test; the UI shows only enabled ones | MVP with Google only, the rest later |
| D6 | Guest data after archiving | stays until the event is deleted | anonymizing names 90 days after closing |
| D7 | Dashboard grid | own implementation on CSS grid + Angular CDK | a library (e.g. gridstack) – requires checking compatibility with Angular 22 and the license |
| D8 | Bell on the guest page | none (one-time page) | bell as everywhere else (§ 4.6 SPEC) |

---

## 10. Completeness review (2026-12-06)

| User requirement | Where in the mockups | Where in the specification | Status |
|---|---|---|---|
| Dashboard with module tiles, pinning from the sidebar | `Main`, `Sidebar`, `MobileMenuPin` | § 1, § 2.1 | done |
| Removal of non-existent options from the sidebar | `Sidebar` ("Pulpit", "Zbiórka zdjęć", "Administracja") | § 1 | done |
| Tile: short description + module image | `ModuleArt`, `TileGrid` | § 2.1, § 2.4 | done |
| Drag & drop on the grid, resizing | `DashboardEdit`, `DashboardEditMobile`, `TileGrid` | § 2.1, § 2.4 | done |
| Layout saved, visible on returning | – | § 2.2 (Identity), § 2.4 (cache, offline, 409) | done |
| Empty dashboard: short instructions with an image | `DashboardEmpty`, `DashboardEmptyMobile` | § 2.1 | done |
| New module: event, collecting photos to the cloud | `PhotoEvents*`, `EventCreate*`, `EventDetail*` | § 3 | done |
| Cloud configuration per event (not permanent) | `EventCreateCloud`, `EventDetail` (connection card) | § 3.1, § 4.2, § 4.3a, § 5.1 | done |
| Test of the configured connection | `EventCreateTest`, `EventCreateTestFail`, `EventDetail` | § 4.7 | done |
| Guides per cloud | `CloudGuide*` | § 4.6 | done |
| QR code + plain link | `EventCreateDone`, `EventDetail`, `QrPoster` | § 3.3 | done |
| Guests upload photos via QR/link | `Guest*` | § 3.2, § 5.2 | done |
| Closing / archiving → QR inactive | `EventClose`, `EventDetailClosed`, `GuestClosed` | § 3.1 | done |
| All mobile views + PWA | `*Mobile`, `Guest*`, `GuestOffline` | § 2.4, § 3.2, § 7 | done |
| New microservice + own database | – | § 4.1, § 4.2 | done |
| Security: access only to its own directory, no copies of photos | `Security` | § 4.3, § 6 | done (to be confirmed in SPIKE B-0) |
| Descriptions for the backend / frontend agents | – | § 2.2–2.4, § 4–8 + HANDOFF | done |

**Added during the review (no separate mockups, modeled on existing components):**
- deleting a single photo by the organizer: the ⋯ menu on a thumbnail in "Ostatnio dodane" → AlertDialog "Usunąć zdjęcie z Dysku? Tej operacji nie cofniesz." (Delete the photo from Drive? This cannot be undone.) → `DELETE …/uploads/{uploadId}` (F4),
- screen for returning from OAuth with an error: wizard step 2 with a message above the list of clouds (code table in § 4.6) and a link to the guide (F3),
- **space warning** during a collection: when the daily test returns `LOW_SPACE`, a notification in the bell + a banner in the details (B5, F4),
- **Administration**: the `photo-drop` key in "Dostęp do modułów" (ADMIN-PANEL), no new screens,
- **observability**: upload metrics (started / completed / rejected per cloud), `complete` time, token refresh errors, an alert at > 5% errors in 15 min; logs without guest file names and without session URLs,
- **load**: a wedding with 150 guests × 30 photos ≈ 4500 uploads in a few hours ≈ 1–2 requests/s to the API (variant A) – fits in one instance; variant B (OneDrive) is a stream of about 4 MB per photo, so at large scale a separate pool of PhotoDrop instances for `/chunks`,
- **backups**: the PhotoDrop database contains no photos, backed up like the other databases; token encryption keys outside the database backup,
- **terms of service and privacy policy**: a "Zbiórka zdjęć" chapter (organizer = controller of the guests' data, FR-TECH = data processor, no storage of photos, retention period of guest names) – required by the Google / Microsoft / Dropbox consent screens (F5, manually).

**Deliberately out of scope:** a photo gallery for guests, moderation before saving, ZIP download from within FR-TECH (the organizer has the folder in their cloud), more than three clouds.
