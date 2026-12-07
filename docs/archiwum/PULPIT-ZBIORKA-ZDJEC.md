# Pulpit z kafelkami i moduł „Zbiórka zdjęć” (PhotoDrop): specyfikacja dla backendu i frontendu

> Aktualny zakres PhotoDrop obejmuje tylko Dysk Google. Opis pozostałych integracji poniżej jest historyczną propozycją i wymaga osobnej decyzji przed implementacją.

Stan: **propozycja z 2026-12-06, wersja 2** (dodane: połączenie z chmurą per wydarzenie, test połączenia, trzy chmury, instrukcje, przegląd kompletności § 10) (sesja projektowa z użytkownikiem). Kontrakt obowiązuje dopiero wtedy, gdy backend wpisze go do `HANDOFF.md` → „Zmiany kontraktu” (zasada z HANDOFF: źródło prawdy to kod C#).
Statusy: `HANDOFF.md`, wiersze „Pulpit: …” i „PhotoDrop: …”. Otwarte decyzje: § 9. Dopóki nie zapadną, obowiązują wartości domyślne opisane przy każdej z nich.

---

## 0. Projekt graficzny

- Kanwa: **https://claude.ai/artifact/S37Kndn7RkbJ7hfdhCw6hf** („FR-TECH – Pulpit i moduł Zbiórka zdjęć”). Kanwa jest prywatna u użytkownika. Jeśli nie masz do niej dostępu, poproś o link.
- To **osobna kanwa**, tak jak przy panelu administratora. Nie jest częścią `frontend/.fr-tech-design/`, bo ten folder nadpisuje kanwa projektanta. Teksty, układ i kolory bierz z kanwy, a kolory zawsze przez tokeny motywu. Gdy projektant przeniesie ekrany na swoją kanwę, wygrywa `.fr-tech-design`.
- Artboardy z ciemnym motywem (w tytule „(ciemny)”) pokazują ten sam ekran w `.dark`. Każdy ekran ma działać w obu motywach i na szerokościach 390, 768 i 1440 px.

| Artboard | Trasa | Co pokazuje |
|---|---|---|
| `Main` | `/app/dashboard` | pulpit z kafelkami, menu ⋯ kafelka, pinezki w sidebarze (działają w trybie Play) |
| `DashboardEdit` | jw. | tryb „Ułóż kafelki”: widoczna siatka, przeciąganie z podglądem miejsca, uchwyt zmiany rozmiaru |
| `DashboardEmpty` | jw. | pusty pulpit: ilustracja + instrukcja w 2 krokach + „Dodaj pierwszy kafelek” |
| `AddTile` | jw. | okno „Dodaj kafelek” (wybór modułu i rozmiaru) |
| `Sidebar`, `TopBar`, `TileGrid`, `ModuleArt`, `Qr` | – | komponenty (sidebar z pinezkami, siatka kafelków, ilustracje modułów, kod QR) |
| `DashboardMobile`, `DashboardEditMobile`, `DashboardEmptyMobile`, `MobileMenuPin`, `TileSheetMobile`, `AddTileMobile` | jw. na 390 px | siatka 2 kolumny, wysuwane menu z pinezkami, arkusze od dołu |
| `PhotoEvents`, `PhotoEventsEmpty` | `/app/photo-drop` | lista wydarzeń (zakładki Aktywne / Zamknięte / Archiwum), stan pusty |
| `EventCreate`, `EventCreateCloud`, `EventCreateTest`, `EventCreateTestFail`, `EventCreateRules`, `EventCreateDone` | `/app/photo-drop/new` | kreator w 4 krokach: Wydarzenie → Chmura (wybór chmury, połączenie **dla tego wydarzenia**, folder, **obowiązkowy test połączenia** – udany / nieudany) → Zasady → Gotowe (QR + link) |
| `EventDetail`, `EventClose`, `EventDetailClosed`, `EventDetailCloudError` | `/app/photo-drop/:eventId` | szczegóły, udostępnianie, statystyki, ostatnie zdjęcia, zasady, **karta „Połączenie z chmurą”** (konto, ostatni test, kiedy wygaśnie, „Testuj połączenie”, „Połącz ponownie / zmień chmurę”); okno „Zakończyć zbiórkę?”; stan zamknięty (dostęp do chmury usunięty); utracony dostęp do Dysku |
| `QrPoster` | `/app/photo-drop/:eventId/poster` | plakat A5 do druku |
| `PhotoEventsMobile`, `EventCreate*Mobile`, `EventDetailMobile`, `EventCloseMobile` | jw. na 390 px | organizator na telefonie |
| `GuestUpload`, `GuestPin`, `GuestUploading`, `GuestOffline`, `GuestDone` | `/e/:code` | strona gościa bez logowania: start, PIN, wysyłanie z postępem, offline z kolejką, podziękowanie |
| `GuestClosed`, `GuestInvalid`, `GuestUnavailable` | `/e/:code` | zbiórka zakończona / zły link / chwilowo niedostępna |
| `GuestDesktop` | `/e/:code` (≥ 640 px) | strona gościa na komputerze (przeciągnij i upuść) |
| `CloudGuide`, `CloudGuideOneDrive`, `CloudGuideDropbox`, `CloudGuideMobile`, `CloudGuideMobileDropbox` | `/app/photo-drop/clouds` (`?provider=`) | „Jak połączyć chmurę”: **tylko instrukcje** (połączenie zakłada się w kreatorze, per wydarzenie) – **instrukcja per chmura** (czego potrzebujesz, gdzie trafią zdjęcia, do czego mamy dostęp, kroki, ekran zgody, odłączanie, problemy) |
| `Security` | – | przepływ zdjęcia, zakres dostępu per chmura, gwarancje, ograniczenia, decyzja A/B |

---

## 1. Porządki w sidebarze (najpierw, bez backendu)

Dziś `APP_MODULES` (`libs/dashboard/feature-shell/src/lib/modules.ts`) ma 6 pozycji. Pięć z nich (Projekty, Wiadomości, Kalendarz, Pliki, Ustawienia) to puste szablony `ModulePage` ze szkieletami z makiety. Decyzja użytkownika z 2026-12-06 (ADMIN-PANEL § 2): panel nie może sugerować funkcji, których nie ma.

- Usuń `projects`, `messages`, `calendar`, `files`, `settings`: z `APP_MODULES`, `ModuleSlug`, i18n (`dashboard.modules.*`, `dashboard.page.*`), `titles.*`, testów i trasy `:module`. `ModulePage` (szkielet) znika.
- `APP_MODULES` staje się **rejestrem modułów** (jedno źródło prawdy dla sidebaru, kafelków, guardów i panelu admina):

```ts
interface AppModuleDef {
  key: 'photo-drop' | 'admin';         // klucz modułu = klucz w deniedModules (ADMIN-PANEL § 2)
  path: string;                         // APP_PATHS: '/app/photo-drop', '/app/admin'
  icon: string;                         // lucideCamera, lucideShield
  label: DashboardKey; description: DashboardKey;
  flag?: FeatureFlagKey;                // 'photoDrop'; admin bez flagi
  access?: 'staff';                     // admin tylko dla Staff
  tile: { art: 'photo' | 'admin'; sizes: TileSize[]; summary?: () => Promise<TileSummary> };
}
```

- Sidebar: „Nawigacja” → **Pulpit**, potem nagłówek **„Moduły”** z modułami, do których użytkownik ma dostęp (flaga + `!deniedModules.includes(key)` + rola), a na końcu dopisek „Kliknij pinezkę, aby dodać moduł na pulpit.” (makieta `Sidebar`). Sekcja „Administracja” z podpozycjami z ADMIN-PANEL zostaje bez zmian, gdy użytkownik jest w `/app/admin/**`.
- Pulpit i Preferencje **nie są** modułami do przypięcia.

---

## 2. Pulpit z kafelkami

### 2.1 Zachowanie (makiety `Main`, `DashboardEdit`, `DashboardEmpty`, `AddTile`, `*Mobile`)

- **Kafelek** = skrót do modułu, do którego użytkownik ma dostęp. Ma ilustrację modułu (`ModuleArt`), nazwę, krótki opis i dane na żywo z modułu. Każdy moduł najwyżej raz.
- **Siatka**: desktop 4 kolumny, wiersz 168 px, odstęp 16 px; mobile (< 640 px) 2 kolumny, wiersz 116 px, odstęp 12 px. Kafelek = `{ module, x, y, w, h }` (1-based), `w` 1–4 (mobile 1–2), `h` 1–3. Wolne pola są dozwolone (użytkownik ustawia, gdzie chce).
- **Treść zależy od rozmiaru**: 1×1 to ilustracja, nazwa i jedna linia danych (`line`). `w ≥ 2` to ilustracja z lewej, opis i 3 statystyki. `h ≥ 2` dodaje listę (np. aktywne zbiórki). Link „Otwórz →” jest od 2×1 / 1×2 w górę, a w 1×1 klikalna jest nazwa.
- **Przypinanie**:
  - desktop: pinezka przy module w sidebarze (widoczna po najechaniu albo fokusie, zawsze widoczna i wypełniona przy przypiętym; `aria-pressed`, `aria-label` „Przypnij do pulpitu: {moduł}” / „Odepnij…”, podpowiedź), także w zwiniętym sidebarze (pinezka w podpowiedzi ikony),
  - mobile: pinezka 44×44 w wysuwanym menu, zawsze widoczna,
  - przycisk „Dodaj kafelek” (okno z listą dostępnych modułów, przypięte wyszarzone z „Na pulpicie”, rozmiar Mały 1×1 / Szeroki 2×1 / Duży 2×2),
  - nowy kafelek trafia na **pierwsze wolne pole** (od góry, od lewej). Z pinezki ma rozmiar 1×1.
- **„Ułóż kafelki”** (przycisk przełączany, `aria-pressed`, w trybie edycji „Gotowe”):
  - pod kafelkami widać pola siatki (przerywana ramka, tło `muted`) plus jeden pusty wiersz na dole, żeby było gdzie upuścić,
  - kafelek przeciąga się za całą powierzchnię (kursor `grab`). Podgląd miejsca upuszczenia to prostokąt `primary` z rozmiarem „2×2” i tekstem „upuść tutaj” albo „pozostałe zjadą w dół”,
  - **uchwyt zmiany rozmiaru** w prawym dolnym rogu (32×32, `primary`, kursor `nwse-resize`): przeciągnięcie na pole ustawia `w`/`h` tak, by kafelek kończył się na tym polu, z ograniczeniem do zakresów,
  - **kolizje**: przeniesiony lub powiększony kafelek ma pierwszeństwo, a nachodzące kafelki zjeżdżają w dół (pod niego), kaskadowo. Algorytm `place()` jest w `TileGrid.dc.html`, przenieś go 1:1 jako czystą funkcję z testami,
  - na mobile chwyt po przytrzymaniu 400 ms (CDK `cdkDragStartDelay`), uchwyt rozmiaru jak na desktopie,
  - na kafelku w trybie edycji: plakietka z uchwytem i rozmiarem („2×2”), przerywana ramka `brand`.
- **Bez myszy i gestów** (WCAG 2.5.7): menu ⋯ kafelka (desktop popover `role="menu"`, mobile arkusz od dołu) zawiera „Otwórz moduł”, „Rozmiar” (presety: desktop 1×1, 2×1, 2×2, 4×1; mobile 1×1, 2×1, 1×2, 2×2; niedostępne wyszarzone), „Przesuń o jedno pole” (←↑↓→) i „Odepnij z pulpitu” (`destructive`). Po każdej zmianie fokus wraca na przycisk ⋯ przeniesionego kafelka, a komunikat idzie do `aria-live` („Przeniesiono kafelek Zbiórka zdjęć na kolumnę 3, wiersz 1”).
- **Snackbar** (§ 4.10 SPEC, wariant Sukces) po każdej zmianie: „Przypięto do pulpitu”, „Odpięto z pulpitu”, „Dodano kafelek”, „Przeniesiono kafelek”, „Zmieniono rozmiar kafelka”; opis „Układ pulpitu zapisany na Twoim koncie.” Błąd zapisu daje snackbar Błąd i przywrócenie poprzedniego układu.
- **Stan pusty** (brak zapisanego układu albo pusta lista): karta z ilustracją `pulpit`, „Twój pulpit jest jeszcze pusty”, 2 kroki („Kliknij pinezkę przy module w menu bocznym.”, „Ułóż kafelki na siatce i wybierz ich rozmiar.”), jeden przycisk „Dodaj pierwszy kafelek” (uproszczone po uwadze użytkownika 2026-12-06). Przy pustym pulpicie pinezka pierwszego modułu w sidebarze jest widoczna od razu jako podpowiedź.
- Moduł, do którego użytkownik stracił dostęp (flaga, `deniedModules`, rola), **znika z pulpitu, ale nie z zapisanego układu**. Wraca na to samo miejsce, gdy dostęp wróci. Puste miejsce po nim zostaje.

### 2.2 Zapis układu: backend (Identity)

**Gdzie:** w serwisie **Identity**, obok preferencji. Układ pulpitu to ustawienie interfejsu konkretnego konta, a to ten sam cykl życia co `UserPreferences` (usuwany razem z kontem). Osobny mikroserwis na jedną tabelę byłby przerostem. Gdy dojdzie więcej ustawień interfejsu, można je wydzielić do serwisu `UserSettings`. Nie wkładamy układu do `IdentityDto` ani do `UpdatePreferences`, żeby nie powiększać odpowiedzi logowania. To osobny zasób, pobierany dopiero na pulpicie.

| Metoda | Ścieżka | Request | Odpowiedź |
|---|---|---|---|
| GET | `/Identity/Dashboard` | – | 200 `DashboardLayoutDto`; brak zapisu → 200 `{ version: 0, desktop: [], mobile: null }` |
| PUT | `/Identity/Dashboard` | `{ version, desktop: TileDto[], mobile: TileDto[] \| null }` | 200 `DashboardLayoutDto` (nowa `version`); 409 `DASHBOARD_CONFLICT` (inna `version` – inne urządzenie zapisało wcześniej); 400 walidacja |

```
TileDto            { module: string, x: int, y: int, w: int, h: int }
DashboardLayoutDto { version: int, desktop: TileDto[], mobile: TileDto[] | null, updatedAt: string }
```

- Walidacja (FluentValidation, kody pól jak w Identity): `module` z listy znanych kluczy (`photo-drop`, `admin`; lista w konfiguracji/stałej współdzielonej z `deniedModules`), bez duplikatów, max 12 kafelków; desktop: `1 ≤ w ≤ 4`, `1 ≤ h ≤ 3`, `x + w − 1 ≤ 4`, `1 ≤ y ≤ 100`; mobile: `w ≤ 2`, `x + w − 1 ≤ 2`; **bez nakładania** (`TILES_OVERLAP`). Kody: `InvalidValue`, `TILES_OVERLAP`, `TOO_MANY_TILES`, `UNKNOWN_MODULE`.
- `mobile: null` = brak osobnego układu. Frontend wylicza go z desktopu: kolejność po (y, x), `w = min(w, 2)`, układanie od góry. Pierwsza zmiana na telefonie zapisuje `mobile` jawnie.
- Model: tabela `DashboardLayouts` (`UserId` PK/FK → `Users`, `Desktop jsonb`, `Mobile jsonb null`, `Version int` – token współbieżności, `UpdatedAt`). Migracja `AddDashboardLayout`. Usuwanie konta (ADMIN-PANEL B7) kasuje kaskadowo.
- Polityka: zalogowany (External). Bez sprawdzania dostępu do modułów: zapisany układ może zawierać moduł bez dostępu, frontend go tylko ukrywa (§ 2.1).

### 2.3 Dane na kafelkach (`summary` modułu)

Każdy moduł z kafelkiem wystawia lekki endpoint podsumowania (cache 60 s w Redis po stronie modułu):

- PhotoDrop: `GET /PhotoDrop/summary` → `{ activeEvents, photosTotal, photosToday, events: [{ id, name, photos, closesAt|null, status }] (max 3, aktywne) }`.
- Administracja: z istniejącego `GET /Identity/admin/users` (`counts.pending`, `total`) i `GET /Notification/admin/sent` (ADMIN-PANEL).
- Frontend: TanStack Query, `staleTime` 60 s, **każdy kafelek pobiera osobno** (błąd jednego nie psuje pulpitu, kafelek pokazuje wtedy samą ilustrację, opis i „Nie udało się wczytać danych” bez snackbara: `errorToast('none')`). Ładowanie: szkielet statystyk.

### 2.4 Pulpit: frontend

- **Biblioteki**: `libs/dashboard/feature-home` (`DashboardHomePage`, okno „Dodaj kafelek”, stan pusty), `libs/dashboard/ui-tile-grid` (siatka, kafelek, uchwyty, czyste funkcje `place`, `findSpot`, `deriveMobile` z testami), `libs/dashboard/data-access-layout` (`DashboardLayoutApi`, Zod z wpisu kontraktu, `DashboardLayoutStore`). Ilustracje modułów jako komponenty SVG z tokenami w `libs/shared/ui` (`<app-module-art kind>`), przeniesione z `ModuleArt.dc.html`.
- **Siatka**: CSS grid (`grid-template-columns: repeat(cols, minmax(0,1fr))`, `grid-auto-rows`) i jawne `grid-column: x / span w; grid-row: y / span h`. Przeciąganie i zmiana rozmiaru przez Angular CDK (`cdkDrag` z `cdkDragBoundary`, przeliczenie pozycji wskaźnika na pole w `cdkDragMoved`, podgląd jako osobny element, upuszczenie przez `place()`). **Bez** `cdkDropList` (to lista 1D, nie siatka 2D). Biblioteki zewnętrznej (np. gridstack) nie dodajemy bez decyzji (§ 9 D7).
- **Zapis**: optymistycznie, `PUT` z debounce 600 ms po ostatniej zmianie (przeciąganie = jedna zmiana). Kopia w `localStorage` (`fr-dashboard:{userId}`), z której pulpit rysuje się od razu przy starcie i offline. Przy 409 pobierz świeży układ, pokaż snackbar Ostrzeżenie „Pulpit zmienił się na innym urządzeniu” i nadpisz lokalny. Offline: zmiany w kolejce, wysyłka po `online`.
- **Pinezka w sidebarze** woła ten sam `DashboardLayoutStore.toggle(key)` (sidebar i pulpit to jeden stan).
- `prefers-reduced-motion`: bez animacji przesuwania (ustawienie natychmiastowe).
- Teksty PL i EN (Transloco), dosłownie z makiet.

---

## 3. Moduł „Zbiórka zdjęć” – opis funkcji

Organizator (zalogowany użytkownik z dostępem do modułu) tworzy **wydarzenie** (wesele, urodziny, impreza firmowa), podłącza swoją **chmurę** (Dysk Google, Microsoft OneDrive albo Dropbox) i dostaje **kod QR oraz link**. Goście bez konta otwierają link, wybierają lub robią zdjęcia i wysyłają je. Zdjęcia lądują w folderze wydarzenia w chmurze organizatora. Organizator może zbiórkę **zamknąć** (link i QR przestają działać, można otworzyć ponownie) albo **zarchiwizować** (dodatkowo ukryta z listy, tylko podgląd).

- Nazwa w UI: **„Zbiórka zdjęć”** (EN: „Photo drop”). Serwis: **`PhotoDrop`**. Klucz modułu: `photo-drop`. Flaga: `photoDrop`.
- Trasy frontendu (`APP_PATHS`): `photoDrop` `/app/photo-drop`, `photoDropNew` `/app/photo-drop/new`, `photoDropEvent` `/app/photo-drop/:eventId`, `photoDropEdit` `/app/photo-drop/:eventId/edit` (kreator bez kroku 4, z wypełnionymi polami), `photoDropPoster` `/app/photo-drop/:eventId/poster`, `photoDropClouds` `/app/photo-drop/clouds` (instrukcje) (query `provider=google|onedrive|dropbox`), **gość** `guestUpload` `/e/:code`.

### 3.1 Cykl życia wydarzenia

```
            utwórz (kreator, folder na Dysku)
                     │
                     ▼
   ┌──────────►  ACTIVE  ──── closesAt minęło (job) ────┐
   │ reopen        │ close                              │
   │               ▼                                    ▼
   └─────────── CLOSED ◄────────────── restore ──── ARCHIVED
                   │ archive ─────────────────────────► ▲
                   └──── close {archive: true} z ACTIVE ┘
   DELETE (z każdego stanu): usuwa dane w FR-TECH, folder i zdjęcia zostają na Dysku
```

- **Połączenie z chmurą jest per wydarzenie** (decyzja użytkownika 2026-12-06): zakładane w kroku 2 kreatora, obowiązkowo testowane (§ 4.7), używane tylko przez to wydarzenie. **Przy przejściu do closed/archived** (ręcznie, automatycznie po `closesAt`, przez usunięcie wydarzenia albo usunięcie konta) token jest **unieważniany i kasowany** po 30-minutowym oknie na dokończenie wysyłek. **Ponowne otwarcie** wymaga ponownego połączenia chmury i udanego testu (ten sam folder i ten sam kod, jeśli konto się zgadza; inne konto → nowy folder).
- **active**: `/e/{code}` przyjmuje zdjęcia.
- **closed**: `/e/{code}` zwraca 410 `EVENT_CLOSED` i gość widzi „Zbiórka zakończona”. „Otwórz ponownie” (= kreator krok 2: połącz + test, potem `reopen`) przywraca **ten sam kod**. W szczegółach brak miniatur (nie mamy już dostępu), jest link „Otwórz folder w chmurze ↗” (zapisany `folderWebUrl`). Gdy `closesAt` jest w przeszłości, przy ponownym otwarciu trzeba je zmienić albo wyczyścić (400 `CLOSES_AT_IN_PAST`).
- **archived**: jak closed, do tego zakładka „Archiwum”, tylko podgląd (bez edycji, bez nowego linku). „Przywróć” przenosi do closed.
- Wysyłki rozpoczęte przed zamknięciem (sesja wydana, upload w toku) **mogą się dokończyć**: `complete` akceptuje upload, którego sesję wydano przed `closedAt`, przez maks. 30 minut.
- **Nowy link** (`rotate-code`): nowy kod, a stary od razu przestaje działać i daje 404 („Nie znaleźliśmy tej zbiórki”). Wydrukowane plakaty trzeba wymienić, co mówi tekst pod przyciskiem.
- **Utrata dostępu do Dysku** (token odwołany, `invalid_grant`, przekroczona przestrzeń): wydarzenie dostaje `EventStorage.Status = error`. Gość widzi „Zbiórka chwilowo niedostępna” (503 `STORAGE_UNAVAILABLE`), organizator baner „Brak dostępu do Dysku Google” i powiadomienie w dzwonku (raz na połączenie).

### 3.2 Strona gościa `/e/:code` (makiety `Guest*`)

- Publiczna (`publicGuard`), `noindex`, bez navbara aplikacji. Górny pasek: logo + „· Zbiórka zdjęć”, przełącznik motywu i „PL / EN” (gość, § 4.9 SPEC, zapis w `localStorage`). Bez dzwonka (strona jednorazowa, dekoracje zbędne): **uwaga do designu**, to wyjątek od § 4.6 i trzeba go potwierdzić w HANDOFF.
- Start: okładka (jeśli jest), data · „Zbiórkę prowadzą: {organizerLabel}”, nazwa (H1), powitanie, pole „Twoje imię” (opcjonalne / wymagane / ukryte – `guestNameMode`), **„Zrób zdjęcie”** (`<input type="file" accept="image/*" capture="environment">`) i **„Wybierz z galerii”** (`multiple`, `accept` z typów wydarzenia), limity, zgoda z linkami do regulaminu i polityki prywatności.
- PIN (gdy `requiresPin`): 4 pola cyfr, `inputmode="numeric"`, autoprzejście, wklejanie całego kodu. Błąd „Nieprawidłowy kod”, po 5 próbach blokada 15 min („Spróbuj ponownie za 14 min”).
- Wysyłanie: tytuł „Wysyłanie: 3 z 6”, łączny pasek (`role="progressbar"`), lista plików z miniaturą (lokalna, `URL.createObjectURL`), stanem (Wysłano ✓ / % / W kolejce / Czeka na sieć / Za duży / Błąd – „Spróbuj ponownie”) i przyciskiem usunięcia przy błędnych. Pliki ponad limit odrzuca już przeglądarka, z opisem.
- Offline: pasek ostrzeżenia „Brak internetu. Zdjęcia czekają w kolejce…”, wysyłka wznawia się sama po `online`.
- Gotowe: „Dziękujemy, {imię}!”, „Wysłano N zdjęć do {organizerLabel}”, licznik „N z {limit} możliwych z tego telefonu”, „Dodaj kolejne zdjęcia”, „Dodaj skrót na ekran główny” (Android: `beforeinstallprompt`; iOS: krótka instrukcja „Udostępnij → Do ekranu początkowego”; przycisk ukryty, gdy aplikacja już zainstalowana).
- Komputer (≥ 640 px): dwie kolumny, przeciągnij i upuść, kod QR „Zdjęcia masz w telefonie?” (`GuestDesktop`).
- Błędy: 404 → `GuestInvalid`, 410 → `GuestClosed` (z nazwą wydarzenia), 503 → `GuestUnavailable` z „Spróbuj ponownie”, 429 → komunikat w miejscu przycisku „Za dużo prób, odczekaj chwilę”.

### 3.3 Panel organizatora (makiety `PhotoEvents*`, `EventCreate*`, `EventDetail*`, `QrPoster`)

- Lista: zakładki z licznikami, wyszukiwarka (po nazwie), karty: mozaika (zdjęcie okładki albo placeholder), status, nazwa, data, liczba zdjęć i osób, „Dysk Google”, notka (auto-zamknięcie / nieaktywny link / „Zdjęcia zostają na Dysku”), akcje: QR, „Kopiuj link”, „Szczegóły” / „Otwórz ponownie” / „Przywróć”. Stan pusty z 3 krokami.
- Kreator: krok 1 nazwa (≤ 80, też nazwa folderu), data, podpis organizatora (≤ 60), powitanie (≤ 500), okładka (JPG/PNG ≤ 5 MB). Krok 2 Chmura: lista chmur włączonych na backendzie (`GET /PhotoDrop/providers`) jako radio, przy każdej stan („Połączono jako …” / „Nie połączono · za darmo N GB”), „Połącz” (OAuth przez przekierowanie, powrót do kroku 2) i link „Instrukcja” → `/app/photo-drop/clouds?provider=…`. Pod spodem folder „Utwórz nowy” (Google: `Mój dysk › FR-TECH Zbiórki › {nazwa}`, OneDrive/Dropbox: `Aplikacje › FR-TECH › {nazwa}`) albo „Wybierz folder utworzony wcześniej przez FR-TECH”, wolne miejsce, a na końcu **„Test połączenia”**: przycisk „Testuj połączenie”, lista 7 kroków z ✓ / ! / – i czasem, podsumowanie. **„Dalej: zasady” jest nieaktywne, dopóki test nie przejdzie** (zmiana chmury, konta lub folderu zeruje wynik). Nieudany test pokazuje przyczynę po ludzku i link do instrukcji (`EventCreateTestFail`). Krok 3 zasady: zamknięcie ręczne / automatyczne (data i godzina, strefa użytkownika, wysyłane w UTC), imię gościa, limit na osobę (50 / 100 / 200 / bez limitu), filmy (wył. domyślnie), PIN, powiadomienia. Krok 4: QR, link, „Kopiuj”, PNG/SVG, „Drukuj plakat”, „Udostępnij” (Web Share API, fallback kopiuj), wskazówka. Stan kreatora trzymany w komponencie. Wydarzenie powstaje dopiero po „Utwórz wydarzenie” (jedno `POST`).
- Szczegóły: nagłówek ze statusem i ścieżką folderu („Otwórz na Dysku ↗” → `storage.folder.webUrl`), akcje zależne od statusu, banery (zamknięta / archiwum / brak dostępu do Dysku), karta „Udostępnij gościom” (QR wyszarzony z „Nieaktywny”, gdy nie active), statystyki, „Ostatnio dodane” (miniatury przez proxy § 4.5, tylko gdy active, autor, czas; „Wszystkie na Dysku Google ↗”), „Zasady” + „Edytuj zasady”, „Najwięcej dodali”, „Usuń wydarzenie” (AlertDialog z wpisaniem nazwy).
- Okno „Zakończyć zbiórkę?”: radio „Zamknij” / „Zamknij i przenieś do archiwum”, informacja, że zdjęcia zostają na Dysku.
- **Karta „Połączenie z chmurą”** w szczegółach: chmura, konto, status (Działa / Brak dostępu / Zakończone), ostatni test, „Dostęp wygaśnie: przy zamknięciu (auto: {closesAt})”, przyciski „Testuj połączenie” (ten sam test, wynik w snackbarze + data testu), „Połącz ponownie / zmień chmurę” (kreator krok 2 w trybie edycji), „Instrukcja”. Po zamknięciu: „Dostęp do chmury usunięty…”, „Otwórz folder w chmurze ↗”.
- **Jak połączyć chmurę** (`CloudGuide*`, tylko instrukcje, bez łączenia): po lewej lista chmur (zakładki pionowe, `role="tablist"`), po prawej panel wybranej: 3 kafelki (Potrzebujesz / Zdjęcia trafią do / FR-TECH ma dostęp do), „Jak połączyć (w kroku 2 kreatora)” (6 kroków dla Google: … → powrót do kreatora → „Testuj połączenie”; 6 dla OneDrive i Dropboxa), „Co zobaczysz na ekranie zgody” (schemat okna), „Jak odłączyć”, „Coś nie działa?”. Mobile: segmenty na górze, sekcje jako akordeon (`<details>`). Treści instrukcji są w § 4.6 – teksty dosłownie z kanwy, w plikach i18n (nie z backendu), żeby tłumaczyć je razem z UI.
- Plakat: A5 pionowo, druk przez `@media print` (`@page { size: A5 }`), kod QR jako SVG (ostry w druku), stałe kolory jasne niezależnie od motywu (wyjątek jak na planszy palety), krótki adres pod kodem.
- QR generuje **frontend** (biblioteka `qrcode`, MIT, poziom korekcji `M`, znak logo na środku ≤ 15% powierzchni przy poziomie `Q`). Backend zwraca tylko `guestUrl`.

---

## 4. Architektura PhotoDrop

### 4.1 Decyzja: osobny mikroserwis i osobna baza

- **Nowy serwis `PhotoDrop`** (`microservices/PhotoDrop/PhotoDrop.{Api,Application,Core,Infrastructure,Contracts}`) według `.claude/skills/backend-architecture/NEW-SERVICE.md` (wzór: Notification). Ma jedną odpowiedzialność: wydarzenia, połączenia z chmurą i przyjmowanie zdjęć. Ma też inny profil ruchu niż reszta: publiczne, anonimowe endpointy z dużą liczbą żądań na weselu w sobotę wieczorem. Skaluje się i wdraża niezależnie.
- **Własna baza `MyAppPhotoDrop`**. Jak każdy serwis (Identity, Mailer, Notification, ActionTokens) ma swoją bazę na wspólnym serwerze Postgres. Na produkcji dostaje **osobnego użytkownika bazy z uprawnieniami tylko do niej**. Powód: serwis trzyma zaszyfrowane tokeny Google (najbardziej wrażliwe dane w systemie), a izolacja ogranicza skutki wycieku z innego serwisu. Osobna **instancja** Postgresa nie jest dziś potrzebna, bo daje głównie izolację zasobów (backupy, obciążenie). Rozważyć przy dużym ruchu (§ 9 D3). Żaden inny serwis nie czyta tej bazy: dane tylko przez API lub zdarzenia.
- **Redis** (już jest): limity żądań, stan OAuth (`state`, 10 min), cache `summary` (60 s), krótkotrwałe access tokeny Google (≤ 55 min, zaszyfrowane).
- **RabbitMQ / MassTransit** (już jest):
  - wysyła istniejące `Notification.Contracts.SendUserNotification` (zbiorczo: „27 nowych zdjęć w »Wesele Ani i Tomka«”, najwyżej raz na godzinę na wydarzenie; „Zbiórka zamknięta automatycznie”; „Brak dostępu do Dysku Google”),
  - konsumuje `UserDeleted` z Identity (ADMIN-PANEL B7): kasuje (i wg reguły unieważnia) tokeny `EventStorage` i `PendingConnection`, wydarzenia i uploady użytkownika. Konsument jest idempotentny.
- **Bez zależności synchronicznej** od innych serwisów w ścieżce gościa. Dostęp organizatora do modułu sprawdza claim z JWT (`denied_modules` / rola, ADMIN-PANEL § 2) i flagę z konfiguracji. Nie ma wywołania do Identity przy każdym żądaniu.
- **Gateway**: trasa `PhotoDrop/{**catch-all}` → `PhotoDropCluster` (`appsettings.json` + `Development`), wpis w `apps/web/proxy.conf.json` (frontend). Limit rozmiaru ciała w Gateway nie dotyczy zdjęć (lecą do Google), ale ustaw 1 MB dla `PhotoDrop/**` poza okładką (`/cover`: 6 MB).
- **Zadania w tle** (`BackgroundService` + `TimeProvider`, z blokadą na jedną instancję: `pg_try_advisory_lock`): co minutę auto-zamykanie po `closesAt`, co godzinę zbiorcze powiadomienia, co 15 min sprzątanie `pending` uploadów starszych niż 24 h (status `expired`, plik na Dysku nie powstał, bo Drive tworzy go dopiero po ukończeniu), co 5 min kasowanie tokenów wydarzeń zamkniętych > 30 min temu (`RevokeAfter`), co godzinę kasowanie nieprzypiętych `PendingConnection` po 24 h, raz na dobę test zdrowia połączeń aktywnych wydarzeń (§ 4.7, bez kroku 4).

### 4.2 Model danych (`MyAppPhotoDrop`)

```
PendingConnection  Id, OwnerUserId (idx), Provider ('google'|'onedrive'|'dropbox'), AccountEmail, AccountSubject,
                   EncryptedRefreshToken, KeyId, Scopes, FolderId (null), FolderName, FolderWebUrl,
                   LastTest (jsonb null), LastTestOk (bool), CreatedAt, ExpiresAt (CreatedAt + 24 h)
                   -- połączenie z kreatora, zanim powstanie wydarzenie; nieprzypięte po 24 h → revoke (wg reguły) + usunięcie
EventStorage       EventId (PK, FK → PhotoEvent, 1:1), Provider, AccountEmail, AccountSubject,
                   EncryptedRefreshToken (bytea null – null po zamknięciu), KeyId, Scopes,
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
Upload             Id, EventId (FK, idx), DeviceId (Guid, idx z EventId), GuestName (60 null),
                   OriginalName (255), MimeType, DeclaredBytes (bigint), DriveFileId (null),
                   Status ('pending'|'done'|'rejected'|'expired'|'deleted'), RejectReason (null),
                   CreatedAt, CompletedAt
```

- **Nie zapisujemy**: treści zdjęć, adresów IP, user-agentów, URL sesji wysyłania (zwracamy je gościowi i zapominamy), e-maili gości.
- `GuestName` i `DeviceId` to dane gościa: usuwane razem z wydarzeniem. Przy archiwizacji zostają, bo potrzebne są do statystyk (§ 9 D6).
- Usunięcie wydarzenia: twarde usunięcie wierszy `PhotoEvent` + `Upload` (bez soft delete, nic nie trzymamy „na wszelki wypadek”).

### 4.3 Chmury: abstrakcja i wybór sposobu przesyłania

Kod serwisu zależy od interfejsu `IStorageProvider` (Core) z implementacjami w Infrastructure: `GoogleDriveProvider`, `OneDriveProvider`, `DropboxProvider`. Metody: `BuildAuthorizationUrl`, `ExchangeCode`, `Refresh`, `Revoke`, `EnsureEventFolder`, `ListOwnFolders`, `GetQuota`, `BeginUpload` (zwraca `DirectUpload { url, method, headers, chunkSize }` albo `ProxyUpload`), `ProxyChunk` (dla wariantu B), `VerifyUpload`, `Delete`, `GetThumbnail`. Włączone chmury z konfiguracji (`PhotoDrop:Providers:{Google|OneDrive|Dropbox}:Enabled`), a `GET /PhotoDrop/providers` zwraca `[{ key, name, enabled, freeQuotaHint }]`. UI pokazuje tylko włączone (żadnych „Wkrótce”).

| | Dysk Google | Microsoft OneDrive | Dropbox |
|---|---|---|---|
| Uprawnienie | `https://www.googleapis.com/auth/drive.file` (+ `openid email`) | delegowane `Files.ReadWrite.AppFolder`, `offline_access`, `User.Read` | aplikacja typu **App folder**; zakresy `files.content.write`, `files.content.read`, `files.metadata.read`, `account_info.read` |
| Zakres dostępu | per plik: tylko pliki i foldery utworzone przez FR-TECH | **jeden folder**: `Aplikacje/FR-TECH` (`/me/drive/special/approot`) | **jeden folder**: `Aplikacje/FR-TECH` (ścieżki API liczone od niego) |
| Folder wydarzenia | `FR-TECH Zbiórki/{nazwa}` w Mój dysk (tworzony przez nas) | `approot/{nazwa}` | `/{nazwa}` w folderze aplikacji |
| Przesyłanie | **bezpośrednio** (A): sesja wznawialna, URL sesji bez tokenu, ważny tydzień | **przez serwer** (B): Microsoft zapowiedział, że od 1.04.2027 `uploadUrl` z `createUploadSession` nie będzie działał bez tokenu przy każdym kawałku pliku, więc nie można go dać gościowi. Kawałki 10 MiB (wielokrotność 320 KiB) strumieniowane w pamięci | **bezpośrednio** (A): `files/get_temporary_upload_link` (jednorazowy, ważny maks. 4 h) dla plików ≤ 150 MB; większe (filmy) przez serwer `upload_session/*` |
| Weryfikacja po wysłaniu | `files.get` (size, mimeType, md5Checksum, parents) | `GET driveItem` (size, file.mimeType, hashes, parentReference) | `files/get_metadata` (size, content_hash, path) |
| Odłączenie (revoke) | `https://oauth2.googleapis.com/revoke` | brak endpointu revoke dla kont osobistych: kasujemy token u nas, a użytkownika kierujemy do ustawień konta Microsoft (instrukcja) | `auth/token/revoke` |
| Konfiguracja po stronie FR-TECH | Google Cloud: projekt, Drive API, ekran zgody External, klient OAuth Web | Microsoft Entra: rejestracja aplikacji „konta w dowolnym katalogu + osobiste konta Microsoft”, platforma Web, przekierowanie, sekret klienta, uprawnienia delegowane jw. | Dropbox App Console: „Scoped access”, „App folder”, nazwa folderu FR-TECH, zakresy jw., przekierowanie, PKCE, `token_access_type=offline` |

Wspólne: OAuth 2.0 Authorization Code z PKCE po stronie serwera, `state` w Redis (10 min, powiązany z userId), po wymianie kodu **sprawdzenie przyznanych zakresów** (szerszy lub inny zakres → odrzucenie, 400 `SCOPE_MISMATCH`), refresh token szyfrowany (§ 6). Przekierowania: `https://{domena}/PhotoDrop/connections/{provider}/callback` (+ `http://localhost:4200/...` w dev). Sekrety w `PHOTODROP_SETTINGS`: `Providers:Google:{ClientId,ClientSecret}`, `Providers:OneDrive:{ClientId,ClientSecret}`, `Providers:Dropbox:{AppKey,AppSecret}`, `TokenEncryption:Keys`, `PublicBaseUrl`, `AppOrigin`.

Kolejność wdrożenia: Google (B2) → Dropbox (B2b) → OneDrive (B2c, wymaga wariantu B, czyli strumieniowania w PhotoDrop). Każda chmura jest włączana flagą w konfiguracji dopiero po teście end-to-end.

### 4.3a Szczegóły Google (zweryfikowane w dokumentacji Google, 2026-12-06)

- **Zakres OAuth: wyłącznie `https://www.googleapis.com/auth/drive.file`** (+ `openid`, `email` do pokazania konta). Google opisuje go jako zakres niewrażliwy z dostępem per plik i zaleca go zamiast pełnego `drive`, który jest zakresem ograniczonym (`restricted`). Aplikacja z `drive.file` widzi i zmienia **tylko pliki i foldery, które sama utworzyła** (albo które użytkownik jej wskazał w Google Picker). **Nie korzystamy z Pickera**: folder wydarzenia i każdy plik w nim tworzy FR-TECH. Dostęp obejmuje więc dokładnie zdjęcia ze zbiórek i ich foldery, a nie np. pliki, które organizator sam dorzuci do tego folderu.
- To mocniejsze ograniczenie niż „jeden katalog”: Google nie ma zakresu „tylko folder X”, a per plik oznacza, że reszta Dysku jest dla nas niewidoczna i nienaruszalna. Na ekranie zgody Google pokaże coś w rodzaju „Wyświetlanie, edytowanie, tworzenie i usuwanie tylko tych plików z Dysku Google, których używasz w tej aplikacji”.
- Przepływ: OAuth 2.0 Authorization Code z PKCE po stronie serwera. `POST /PhotoDrop/connections/google/start` zwraca `authorizationUrl` (`access_type=offline`, `prompt=consent`, `include_granted_scopes=false`, `state` = losowe 32 B powiązane z userId w Redis na 10 min). `GET /PhotoDrop/connections/google/callback` wymienia kod, sprawdza `state` i to, że w `scope` jest **tylko** `drive.file` (inaczej 400 `SCOPE_MISMATCH`), zapisuje `PendingConnection` i przekierowuje na `returnTo` (np. `/app/photo-drop/new?step=2&pendingConnectionId=…`, albo `?error=…`).
- **Google Cloud (do zrobienia ręcznie przez właściciela, PODSUMOWANIE „Do zrobienia”)**: projekt, włączone Drive API, ekran zgody „External” z nazwą FR-TECH, logo, domeną, linkami do polityki prywatności i regulaminu (strony muszą istnieć), klient OAuth „Web” z przekierowaniem `https://{domena}/PhotoDrop/connections/google/callback` (+ `http://localhost:4200/...` w dev). Zakresy niewrażliwe wymagają tylko podstawowej weryfikacji marki. W trybie „Testing” działa najwyżej dla dodanych testerów. Sekrety: patrz § 4.3 (`PHOTODROP_SETTINGS`).
- **Unieważnianie przy połączeniu per wydarzenie – uwaga Google**: `oauth2.googleapis.com/revoke` unieważnia całe przyzwolenie (wszystkie tokeny tej aplikacji dla tego konta), więc zepsułoby inne aktywne wydarzenia na tym samym koncie Google. Reguła: przy zamknięciu **kasujemy token u nas zawsze**, a revoke u dostawcy wołamy tylko wtedy, gdy żadne inne aktywne wydarzenie tego właściciela nie używa tego samego konta (`provider` + `accountSubject`). To samo dla Dropboxa (ostrożnie, choć tam revoke dotyczy tokenu). OneDrive: tylko kasowanie.
- **Wysyłanie (wariant A, rekomendowany, § 9 D1)**: wznawialny upload Drive API (`uploadType=resumable`). Backend inicjuje sesję tokenem właściciela, a przeglądarka gościa wysyła bajty bezpośrednio na zwrócony URL sesji. Według dokumentacji Drive URL sesji wygasa po tygodniu. Backend inicjuje sesję z nagłówkiem `Origin: {AppOrigin}`, żeby przeglądarka mogła robić PUT (CORS). **SPIKE B-0** potwierdza to w praktyce (PUT z przeglądarki, odczyt odpowiedzi z `id`, wznowienie zapytaniem `Content-Range: bytes */{size}`) przed budową reszty. Jeśli CORS nie zadziała, przechodzimy na wariant B.

### 4.4 Przepływ jednego zdjęcia (wariant A – Google; Dropbox analogicznie z `get_temporary_upload_link`, OneDrive przez serwer § 4.4a)

1. **Przeglądarka** sprawdza typ (rozszerzenie + `file.type`), rozmiar i limit urządzenia. HEIC wysyłamy bez konwersji.
2. `POST /PhotoDrop/public/events/{code}/uploads` `{ fileName, mimeType, size, deviceId, guestName?, pinToken? }`. Backend sprawdza: wydarzenie active, połączenie active, typ na białej liście (`image/jpeg|png|heic|heif|webp`, przy filmach `video/mp4|quicktime`), rozmiar ≤ limit, limit urządzenia (`count(Upload where EventId, DeviceId, Status in pending|done)`), PIN token, limity żądań.
3. Backend odświeża w razie potrzeby access token i woła `POST https://www.googleapis.com/upload/drive/v3/files?uploadType=resumable` z metadanymi `{ name: "{yyyyMMdd-HHmmss}_{guest|Gosc}_{n}.{ext}", parents: [DriveFolderId], appProperties: { frtech: "1", eventId, uploadId } }` i nagłówkami `X-Upload-Content-Type`, `X-Upload-Content-Length`, `Origin`. Zapisuje `Upload(pending)` i zwraca `{ uploadId, uploadUrl, chunkSize: 8388608 }`. **URL sesji nie jest logowany ani zapisywany.** Nazwę pliku od gościa przycinamy i czyścimy (bez ścieżek i znaków sterujących), a do nazwy na Dysku trafia tylko rozszerzenie.
4. **Przeglądarka** robi PUT kawałkami po 8 MiB (wielokrotność 256 KiB) bezpośrednio do Google. Po zerwaniu sprawdza stan i wznawia.
5. `POST /PhotoDrop/public/events/{code}/uploads/{uploadId}/complete` `{ deviceId }`. Backend znajduje plik po `appProperties` (`files.list q="appProperties has { key='uploadId' and value='…' }"`, nie ufa `id` od klienta) i pobiera `id,size,mimeType,md5Checksum,parents`. **Odrzuca i usuwa** plik, gdy rodzic ≠ folder wydarzenia, rozmiar ≠ zadeklarowany, typ spoza listy. Wynik: `done` → 200 `{ status, uploadedCount, remaining }`, `rejected` → 422 `UPLOAD_REJECTED`.
6. Licznik dla powiadomienia zbiorczego rośnie, a cache `summary` jest unieważniany.

### 4.4a Przesyłanie przez serwer (wariant B – OneDrive, duże pliki Dropbox, opcjonalnie wszystko)

- `POST …/uploads` zwraca `{ uploadId, mode: "proxy", chunkSize }` zamiast `uploadUrl`.
- Przeglądarka wysyła kawałki: `PUT /PhotoDrop/public/events/{code}/uploads/{uploadId}/chunks?offset={n}` (`application/octet-stream`, maks. `chunkSize`, nagłówek `X-Device-Id`).
- Serwis **strumieniuje** kawałek do chmury (`HttpClient` z `StreamContent` z ciała żądania), bez buforowania na dysk i bez trzymania całego pliku w pamięci. Kestrel: `MaxRequestBodySize` = rozmiar kawałka + zapas, `MinRequestBodyDataRate` łagodny dla słabych sieci. Gateway musi przepuszczać ciało do 12 MiB na tej ścieżce i nie buforować (`YARP` domyślnie strumieniuje).
- Pierwszy kawałek: serwis sprawdza sygnaturę pliku (magic bytes JPEG/PNG/HEIC/WebP/MP4/MOV) i przerywa przy niezgodności z deklaracją. To przewaga wariantu B.
- Wznawianie: `GET …/uploads/{uploadId}` → `{ receivedBytes }` (stan sesji pytamy chmurę, nie trzymamy go lokalnie).
- Nic z treści nie trafia do logów (logujemy tylko `uploadId`, rozmiar kawałka, czas, wynik).

### 4.7 Test połączenia (makiety `EventCreateTest`, `EventCreateTestFail`, karta w `EventDetail`)

Cel: organizator wie przed udostępnieniem kodu, że zdjęcia gości dotrą do jego chmury („robi wszystko świadomie”). Test używa **tej samej ścieżki co gość**, łącznie z wysyłką z przeglądarki.

1. `POST /PhotoDrop/pending-connections/{id}/test` (kreator) albo `POST /PhotoDrop/events/{id}/storage/test` (szczegóły) → serwer wykonuje kroki 1–3 i 6–7 sam, a dla kroku 4 zwraca `{ testId, browserUpload: { mode, uploadUrl?, method, headers, size } }`.
2. Przeglądarka wysyła wygenerowany obraz testowy (40 KB, PNG z canvas) dokładnie tak, jak zrobi to gość (direct albo proxy), z limitem czasu 20 s.
3. `POST …/test/{testId}/complete` → serwer weryfikuje (krok 5), usuwa oba pliki testowe (krok 6) i zwraca wynik.

| # | Krok (`key`) | Co robi | Błąd → komunikat |
|---|---|---|---|
| 1 | `auth` | odświeża token, sprawdza zakresy (tylko `drive.file` / `Files.ReadWrite.AppFolder` / App folder) i konto | `TOKEN_INVALID` → „Połącz ponownie”; `SCOPE_MISMATCH` |
| 2 | `folder` | tworzy / znajduje folder wydarzenia | `FOLDER_FAILED`, `ADMIN_POLICY` |
| 3 | `serverWrite` | zapisuje `_test-fr-tech.txt` (1 KB) | `STORAGE_FULL`, `WRITE_FAILED` |
| 4 | `browserUpload` | wysyłka z przeglądarki jak gość | `BROWSER_BLOCKED` (CORS, bloker, sieć firmowa) |
| 5 | `verify` | rozmiar + suma kontrolna + rodzic | `VERIFY_FAILED` |
| 6 | `cleanup` | usuwa pliki testowe | `CLEANUP_FAILED` (ostrzeżenie, nie błąd) |
| 7 | `quota` | wolne miejsce, szacunek „ok. N zdjęć” (4 MB/zdjęcie) | < 1 GB → ostrzeżenie `LOW_SPACE` |

Wynik: `{ ok, testedAt, steps: [{ key, status: "ok"\|"warn"\|"fail"\|"skipped", message, durationMs }] }`, zapisywany jako `LastTest`. `ok` = żaden krok `fail`. Kreator wymaga `ok` dla połączenia, z którym tworzy wydarzenie (backend też: `POST /events` z nieprzetestowanym połączeniem → 409 `CONNECTION_NOT_TESTED`). Limit: 6 testów / 10 min / użytkownik (429). Serwer powtarza kroki 1, 3, 5–7 automatycznie raz na dobę dla aktywnych wydarzeń (zdrowie połączenia), krok 4 tylko na żądanie.

### 4.5 Miniatury i okładka bez przechowywania

- Miniatury w panelu: `GET /PhotoDrop/events/{id}/uploads/{uploadId}/thumbnail` (tylko właściciel). Serwis pobiera `thumbnailLink` z Drive i strumieniuje obraz z tokenem właściciela: bez zapisu na dysk, `Cache-Control: private, no-store`. Jeśli Google nie poda miniatury, frontend pokazuje placeholder. Wydajność: max 12 miniatur na widok, równolegle max 4.
- Okładka: przechowywana **na Dysku organizatora** w folderze wydarzenia (`_okladka.jpg`, utworzona przez FR-TECH). Gość dostaje ją przez `GET /PhotoDrop/public/events/{code}/cover` (strumień, `Cache-Control: public, max-age=300`, tylko gdy wydarzenie active).

### 4.6 Instrukcje dla organizatora per chmura (makiety `CloudGuide*`)

Pełne teksty są na kanwie (PL). Poniżej szkielet, który musi się zgadzać z backendem:

| | Dysk Google | OneDrive | Dropbox |
|---|---|---|---|
| Potrzebujesz | konto Google (prywatne lub Workspace), za darmo 15 GB | konto Microsoft, za darmo 5 GB; Microsoft 365 zależy od administratora | konto Dropbox, Basic 2 GB |
| Zdjęcia trafią do | Mój dysk › FR-TECH Zbiórki › {wydarzenie} | Aplikacje › FR-TECH › {wydarzenie} | Aplikacje › FR-TECH › {wydarzenie} |
| FR-TECH ma dostęp do | tylko plików i folderów utworzonych przez FR-TECH | tylko folderu Aplikacje › FR-TECH | tylko folderu Aplikacje › FR-TECH |
| Kroki | Połącz → wybierz konto → sprawdź nazwę „FR-TECH” → Zezwól → powrót | Połącz → zaloguj → sprawdź nazwę i wydawcę → Tak/Akceptuj → powrót (nie przenoś i nie zmieniaj nazwy folderu) | Połącz → zaloguj → sprawdź nazwę → Zezwól → powrót |
| Odłączenie poza FR-TECH | Konto Google › Bezpieczeństwo › połączenia z aplikacjami innych firm | Konto Microsoft › Prywatność › aplikacje z dostępem | Dropbox › Ustawienia › Połączone aplikacje |
| Typowe problemy (z kodami) | blokada administratora Workspace (`ADMIN_POLICY`), brak miejsca (`STORAGE_FULL`), odwołany dostęp (`STORAGE_UNAVAILABLE`) | wymagana zgoda administratora (`ADMIN_CONSENT_REQUIRED`), wolniejsze wysyłanie (przez serwer) | brak miejsca na Basic (`STORAGE_FULL`), pliki > 150 MB wysyłane w częściach, blokada konta zespołowego |

- Nazwę i logo FR-TECH na ekranach zgody trzeba ustawić w konsolach Google, Microsoft i Dropbox tak samo jak w instrukcji. Instrukcja każe użytkownikowi przerwać, jeśli nazwa jest inna (ochrona przed phishingiem).
- Ścieżki menu w ustawieniach kont zewnętrznych mogą się zmieniać: przed wydaniem sprawdzić je ręcznie i poprawić teksty (zadanie F3).
- Ekran błędu po powrocie z OAuth (`?error=`) pokazuje komunikat z tabeli i link do instrukcji danej chmury.

---

## 5. Kontrakt API PhotoDrop (propozycja)

Format błędów jak w całym systemie: `{ code, reason }`, walidacja 400 `VALIDATION_FAILED` z `errors`; `reason` po `Accept-Language` (PL/EN, `PhotoDropMessages.resx`). JSON camelCase, daty UTC ISO 8601.

### 5.1 Organizator (polityka: zalogowany + dostęp do modułu `photo-drop`; obce wydarzenie → 404)

| Metoda | Ścieżka | Request | Odpowiedź |
|---|---|---|---|
| GET | `/PhotoDrop/summary` | – | `PhotoDropSummaryDto` (§ 2.3) |
| GET | `/PhotoDrop/providers` | – | `[{ key: "google"\|"onedrive"\|"dropbox", name, enabled, freeQuotaHint }]` |
| POST | `/PhotoDrop/connections/{provider}/start` | `{ returnTo?, eventId? }` (`returnTo` tylko `/app/photo-drop…`; `eventId` = ponowne połączenie istniejącego wydarzenia) | `{ authorizationUrl }`; wyłączona chmura → 404 `PROVIDER_DISABLED` |
| GET | `/PhotoDrop/connections/{provider}/callback` | query `code`, `state` | tworzy `PendingConnection`; 302 na `returnTo?pendingConnectionId=…` (albo `?error=SCOPE_MISMATCH\|ACCESS_DENIED\|ADMIN_CONSENT_REQUIRED\|OAUTH_FAILED`) |
| GET | `/PhotoDrop/pending-connections/{id}` | – | `{ id, provider, accountEmail, folder?, lastTest?, expiresAt }` |
| PUT | `/PhotoDrop/pending-connections/{id}/folder` | `{ mode: "new"\|"existing", folderId?, name }` | j.w. (zeruje `lastTest`) |
| POST | `/PhotoDrop/pending-connections/{id}/test` + `/test/{testId}/complete` | – | § 4.7 |
| DELETE | `/PhotoDrop/pending-connections/{id}` | – | 204 (porzucenie kreatora / zmiana chmury) |
| GET | `/PhotoDrop/pending-connections/{id}/folders` | – | `[{ id, name, createdAt }]` – foldery utworzone przez FR-TECH |
| GET | `/PhotoDrop/pending-connections/{id}/quota` | – | `{ usedBytes, limitBytes \| null }` |
| PUT | `/PhotoDrop/events/{id}/storage` | `{ pendingConnectionId }` (przetestowane) | `PhotoEventDto`; stary token skasowany wg reguły revoke; 409 `CONNECTION_NOT_TESTED` |
| POST | `/PhotoDrop/events/{id}/storage/test` + `/test/{testId}/complete` | – | § 4.7 |
| GET | `/PhotoDrop/events` | `status` = `active\|closed\|archived`, `query?`, `cursor?`, `limit?` (20) | `{ items: PhotoEventListItemDto[], nextCursor, counts: { active, closed, archived } }` |
| POST | `/PhotoDrop/events` | `CreatePhotoEventRequest` | 201 `PhotoEventDto` (folder założony na Dysku) |
| GET | `/PhotoDrop/events/{id}` | – | `PhotoEventDto` |
| PUT | `/PhotoDrop/events/{id}` | jak create bez `pendingConnectionId` | `PhotoEventDto`; archived → 409 `EVENT_ARCHIVED` |
| POST | `/PhotoDrop/events/{id}/close` | `{ archive: bool }` | `PhotoEventDto` |
| POST | `/PhotoDrop/events/{id}/reopen` | `{ pendingConnectionId, closesAt?: string \| null }` | `PhotoEventDto`; 400 `CLOSES_AT_IN_PAST`; 409 `CONNECTION_NOT_TESTED` |
| POST | `/PhotoDrop/events/{id}/archive` / `restore` | – | `PhotoEventDto` |
| POST | `/PhotoDrop/events/{id}/rotate-code` | – | `PhotoEventDto` (nowy `code`, `guestUrl`) |
| PUT / DELETE | `/PhotoDrop/events/{id}/cover` | `multipart/form-data` (JPG/PNG ≤ 5 MB) | `PhotoEventDto` |
| DELETE | `/PhotoDrop/events/{id}` | – | 204 (dane w FR-TECH; Dysk bez zmian) |
| GET | `/PhotoDrop/events/{id}/uploads` | `cursor?`, `limit?` (24) | `{ items: UploadDto[], nextCursor }` |
| GET | `/PhotoDrop/events/{id}/uploads/{uploadId}/thumbnail` | – | `image/*` (strumień) |
| DELETE | `/PhotoDrop/events/{id}/uploads/{uploadId}` | – | 204 (usuwa plik z Dysku, status `deleted`) |
| GET | `/PhotoDrop/events/{id}/stats` | – | `{ photos, videos, guests, bytes, lastUploadAt, topGuests: [{ name \| null, count }] }` |

```
CreatePhotoEventRequest { name, eventDate?, organizerLabel?, greeting?, pendingConnectionId, // przetestowane, folder już ustawiony
                          rules: { closesAt?, guestNameMode, perDeviceLimit?, allowVideos,
                                   pin?: string (4–6 cyfr) | null, notifyOwner } }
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

### 5.2 Gość (anonimowe, limity żądań)

| Metoda | Ścieżka | Request | Odpowiedź |
|---|---|---|---|
| GET | `/PhotoDrop/public/events/{code}` | – | 200 `GuestEventDto`; 404 `EVENT_NOT_FOUND`; 410 `EVENT_CLOSED` `{ code, reason, eventName }`; 503 `STORAGE_UNAVAILABLE` `{ eventName }` |
| GET | `/PhotoDrop/public/events/{code}/cover` | – | `image/*` |
| POST | `/PhotoDrop/public/events/{code}/pin` | `{ pin, deviceId }` | `{ pinToken, expiresAt }` (HMAC, 12 h, związany z eventId + deviceId); 401 `INVALID_PIN` `{ attemptsLeft }`; 429 `TOO_MANY_ATTEMPTS` + `Retry-After` |
| GET | `/PhotoDrop/public/events/{code}/devices/{deviceId}` | – | `{ uploadedCount, remaining \| null }` |
| POST | `/PhotoDrop/public/events/{code}/uploads` | `{ fileName, mimeType, size, deviceId, guestName?, pinToken? }` | 201 `{ uploadId, mode: "direct"\|"proxy", uploadUrl?, method?, headers?, chunkSize }` (direct: PUT kawałkami na `uploadUrl` – Google; jeden POST całego pliku – Dropbox; proxy: § 4.4a); 400 `FILE_TYPE_NOT_ALLOWED`, `FILE_TOO_LARGE`, `GUEST_NAME_REQUIRED`; 401 `PIN_REQUIRED`; 403 `DEVICE_LIMIT_REACHED`; 410; 429; 503 |
| POST | `/PhotoDrop/public/events/{code}/uploads/{uploadId}/complete` | `{ deviceId }` | 200 `{ status: "done", uploadedCount, remaining }`; 409 `UPLOAD_NOT_FINISHED` (plik jeszcze nie istnieje na Dysku); 422 `UPLOAD_REJECTED` `{ reason }` |
| POST | `/PhotoDrop/public/events/{code}/uploads/{uploadId}/abort` | `{ deviceId }` | 204 |

```
GuestEventDto { name, eventDate, organizerLabel, greeting, hasCover, guestNameMode, requiresPin,
                limits: { perDevice: int | null, maxPhotoBytes, maxVideoBytes | null, accept: string[] },
                closesAt }
```

- `deviceId`: losowy UUID v4 generowany przez przeglądarkę i trzymany w `localStorage` (`fr-photodrop-device`). Nie identyfikuje osoby, służy tylko do limitu. Wyczyszczenie danych przeglądarki zeruje limit. Akceptujemy to, bo limit chroni przed przypadkowym zalaniem Dysku, a nie przed atakiem (przed atakiem chronią limity żądań).
- **Limity żądań** (ASP.NET `RateLimiter`, licznik w Redis po IP i po `code`): `GET public/events` 60/min/IP; `uploads` 120/min/IP i 2000/h/wydarzenie; `pin` 5 prób / 15 min / (IP + deviceId); nieznane kody 20/min/IP (utrudnia zgadywanie). Przekroczenie → 429 + `Retry-After`.
- Gateway przekazuje prawdziwy IP (`X-Forwarded-For`, `ForwardedHeaders` z zaufanym proxy). Bez tego limity po IP nie mają sensu.

---

## 6. Bezpieczeństwo (zweryfikowane 2026-12-06; artboard `Security`)

### 6.1 Wymagania użytkownika i jak je spełniamy

| Wymaganie | Rozwiązanie | Pewność |
|---|---|---|
| System ma tylko zapis i odczyt w swoim katalogu, nie w całej chmurze | Google: `drive.file` – per plik, tylko pliki i foldery utworzone przez FR-TECH, bez Pickera. OneDrive: `Files.ReadWrite.AppFolder` – dokładnie jeden folder `Aplikacje/FR-TECH`. Dropbox: aplikacja „App folder” – dokładnie jeden folder `Aplikacje/FR-TECH`. Po połączeniu sprawdzamy przyznane zakresy (`SCOPE_MISMATCH`) | potwierdzone w dokumentacji Google i Microsoft; Dropbox – typ aplikacji z dokumentacji, do potwierdzenia w spike |
| Zdjęcia nie są zapisywane nigdzie poza chmurą organizatora | Google i Dropbox (≤ 150 MB): bajty z przeglądarki prosto do chmury. OneDrive i duże pliki: strumień przez PhotoDrop w pamięci, bez zapisu na dysk, bez logowania treści. Serwer nie widzi treści. Miniatury i okładka strumieniowane z `no-store`. Brak tabel, kolejek i plików z treścią. Service worker nie cache'uje API PhotoDrop ani `googleapis.com` | architektura; wymaga SPIKE B-0 (CORS) |
| Dostęp nie na stałe | Połączenie per wydarzenie; token kasowany (i unieważniany wg reguły z § 4.3a) po zamknięciu + 30 min; nieużyte połączenia z kreatora kasowane po 24 h | projekt |
| Świadome połączenie | obowiązkowy test (§ 4.7) przed utworzeniem wydarzenia, ponawialny w szczegółach; codzienna kontrola zdrowia | projekt |
| Bezpieczne tokeny | Refresh token szyfrowany AES-256-GCM (klucz w sekrecie `PHOTODROP_SETTINGS`, rotacja przez `KeyId`), tylko w bazie PhotoDrop (osobny użytkownik DB), nigdy w odpowiedziach API, logach i przeglądarce. Access token tylko w pamięci/Redis ≤ 55 min. Revoke przy odłączeniu i usunięciu konta | projekt |

### 6.2 Model zagrożeń (skrót)

| Zagrożenie | Ochrona |
|---|---|
| Zgadywanie kodów wydarzeń | kod 10 znaków z alfabetu Crockford base32 (32^10 ≈ 2^50), generowany `RandomNumberGenerator`, limit nieznanych kodów na IP, opcjonalny PIN, „Wygeneruj nowy link” |
| Przechwycony URL sesji wysyłania | działa tylko dla jednego pliku o zadeklarowanym rozmiarze i typie, w folderze wydarzenia, maks. tydzień (limit Google). Tylko HTTPS, nie logowany. Kontrola po `complete` (rozmiar, typ, rodzic) |
| Zalanie Dysku organizatora | limit na urządzenie, limit na wydarzenie na godzinę, rozmiar pliku, auto-zamknięcie, organizator może zamknąć i usuwać pliki |
| Złośliwy plik o fałszywym typie | biała lista typów, kontrola typu z metadanych Google po wysłaniu. W wariancie A treść nie jest skanowana przez nas: **ograniczenie świadome** (wariant B to naprawia, § 9 D1). Zdjęć nie wyświetlamy publicznie, więc nie ma ryzyka XSS po naszej stronie |
| CSRF / przejęcie połączenia OAuth | `state` + PKCE, `state` powiązany z userId, jednorazowy, 10 min; `returnTo` tylko z białej listy ścieżek |
| Wyciek bazy PhotoDrop | tokeny zaszyfrowane kluczem spoza bazy, brak treści zdjęć, minimum danych gości |
| Inny użytkownik czyta cudze wydarzenia | każde zapytanie filtrowane po `OwnerUserId` z JWT, obce id → 404 (nie 403) |
| Nadużycie PIN-u | hash PBKDF2-SHA256 (100k iteracji, sól), 5 prób / 15 min, `pinToken` HMAC związany z wydarzeniem i urządzeniem |
| Prywatność gości (RODO) | bez kont i e-maili, imię opcjonalne, IP tylko w limiterze (TTL), usuwanie z wydarzeniem; informacja przy wysyłce + linki do regulaminu i polityki (do uzupełnienia o rozdział „Zbiórka zdjęć”: kto jest administratorem danych – organizator; FR-TECH jako podmiot przetwarzający) |
| Lokalizacja w zdjęciach (EXIF GPS) | domyślnie zostaje (jak przy zwykłym wysłaniu pliku). Usuwanie wymaga wariantu B albo obróbki w przeglądarce (§ 9 D2) |
| Konta Google Workspace z blokadą aplikacji | czytelny komunikat przy `admin_policy_enforced` / `access_denied` |

### 6.3 Co dokładnie zobaczy organizator w Google

Ekran zgody Google z nazwą i logo FR-TECH oraz jednym uprawnieniem do Dysku (tylko pliki używane w tej aplikacji). Dostęp kończy się sam przy zamknięciu wydarzenia; organizator może go też odebrać w ustawieniach konta Google („Aplikacje innych firm”). Odłączenie po stronie Google wykrywamy przy następnym odświeżeniu tokenu (`invalid_grant`) i wtedy wydarzenie przechodzi w `EventStorage.Status = error`.

---

## 7. Frontend PhotoDrop

Konwencje z `frontend/.claude/notes/DESIGN-SYNC.md` i `frontend/.claude/CLAUDE.md` (Transloco, Signal Forms + Zod Mini, ZardUI, tokeny, `apiErrorInterceptor`, guard na każdej trasie, testy).

- **Biblioteki** (`scope:photo-drop`): `libs/photo-drop/data-access` (`PhotoDropApi`, `PhotoDropPublicApi`, schematy Zod **dopiero z wpisu w „Zmiany kontraktu”**, wcześniej mock w `apps/web-e2e/src/support/photo-drop-mock.ts`), `libs/photo-drop/feature-owner` (lista, kreator, szczegóły, plakat, kafelek pulpitu), `libs/photo-drop/feature-guest` (strona `/e/:code`, silnik wysyłania), `libs/photo-drop/ui` (karta wydarzenia, QR, kroki kreatora, element listy wysyłania), `libs/photo-drop/util-upload` (kolejka, wznawianie, czyste funkcje z testami).
- **Trasy**: owner jako dzieci `/app` z `moduleGuard('photo-drop')` (flaga `photoDrop` + `deniedModules`, ADMIN-PANEL F1); gość `/e/:code` z `publicGuard`, ładowany leniwie, **bez** pobierania dashboardu. Inicjalizacja z § 4.8 SPEC na tej trasie: `IsAuthorized` nie jest potrzebne gościowi, więc nie blokuj splasha, gdy zawiedzie.
- **Flaga**: `photoDrop` w `FeatureFlagsConfiguration` (backend) i `FeatureFlagMap` (frontend, domyślnie `false` przy braku backendu). Klucz `photo-drop` na liście dozwolonych `deniedModules` (ADMIN-PANEL § 2 i § 3.2: walidacja `PUT …/modules`) oraz w panelu admina „Dostęp do modułów”.
- **Silnik wysyłania gościa** (`util-upload`):
  - kolejka w IndexedDB (rekord: plik jako `Blob`, `uploadId`, `uploadUrl`, przesunięcie). Pliki leżą **tylko na urządzeniu gościa** i są usuwane po `done`, `rejected` albo „Usuń z listy”,
  - równolegle 2 pliki, kawałki 8 MiB, ponawianie z wykładniczym odstępem (1, 2, 4, 8, 16 s, potem stop i „Spróbuj ponownie”), wznowienie przez zapytanie o stan sesji,
  - `navigator.onLine` + zdarzenia `online`/`offline` sterują kolejką. Background Sync nie działa na iOS, dlatego komunikat „Nie zamykaj strony”,
  - `navigator.wakeLock` (gdy dostępny) w trakcie wysyłania,
  - po `complete` licznik z odpowiedzi zastępuje lokalny.
- **Service worker** (`apps/web/ngsw-config.json`): `/PhotoDrop/**` i `https://www.googleapis.com/**` **nie mogą** trafić do `dataGroups` z cache. Dopisz test konfiguracji. Manifest bez zmian (`start_url` aplikacji). „Dodaj skrót” na stronie gościa otwiera aplikację na `/e/:code` przez parametr w URL (`?source=pwa`).
- **QR i plakat**: `qrcode` (MIT) do SVG i PNG (`toDataURL`, 1024 px). Nazwa pliku `zbiorka-{slug-nazwy}-qr.png`. Plakat to osobna trasa z `@media print`.
- **Udostępnianie**: `navigator.share({ title, text: 'Dodaj zdjęcia z wydarzenia…', url })` z fallbackiem „Kopiuj link” + snackbar „Skopiowano link”.
- **Capacitor (aplikacja mobilna)**: organizator korzysta jak z webu. OAuth Google w natywnej aplikacji wymaga zewnętrznej przeglądarki (Google blokuje WebView): `@capacitor/browser` + powrót przez deep link. Do czasu wdrożenia przycisk „Połącz z Dyskiem Google” w aplikacji natywnej otwiera przeglądarkę systemową z informacją „Dokończ łączenie w przeglądarce i wróć do aplikacji”.
- Teksty PL/EN dosłownie z kanwy.

---

## 8. Kolejność prac (tickety)

Backend (B), frontend (F). Frontend może zacząć ekrany na mockach od razu, ale integrację robi po statusie B: done.

| # | Zadanie | Zależy od |
|---|---|---|
| F0 | Sidebar: usunięcie 5 pustych modułów, rejestr modułów (§ 1) | – |
| B-D1 | Identity: `DashboardLayouts` + `GET/PUT /Identity/Dashboard` (§ 2.2) | – |
| F-D1 | `ui-tile-grid` (siatka, drag, resize, `place`/`findSpot`/`deriveMobile` + testy) | F0 |
| F-D2 | pulpit: kafelki, pinezki w sidebarze, „Dodaj kafelek”, stan pusty, mobile, zapis i cache | F-D1, B-D1 (mock wcześniej) |
| B-0 | **SPIKE**: resumable upload z przeglądarki do Drive (CORS z `Origin`, odczyt `id`, wznowienie), `drive.file` + folder tworzony przez aplikację, `thumbnailLink` przez proxy; Dropbox `get_temporary_upload_link` z przeglądarki (CORS, limit rozmiaru); OneDrive `approot` + strumień przez serwer. Wynik do HANDOFF → potwierdza warianty per chmura | konta deweloperskie Google / Microsoft / Dropbox (ręcznie) |
| B1 | szkielet serwisu PhotoDrop wg NEW-SERVICE.md (baza `MyAppPhotoDrop`, Gateway, Dockerfile, CI, `PHOTODROP_SETTINGS`), flaga `photoDrop`, klucz `photo-drop` w `deniedModules` | – |
| B2 | `IStorageProvider` + połączenie Google: OAuth + PKCE, `PendingConnection` → `EventStorage`, szyfrowanie tokenów, odświeżanie, reguła revoke, **test połączenia** (§ 4.7), `providers` | B1, B-0 |
| B2b | Dropbox: aplikacja App folder, OAuth, `get_temporary_upload_link` (≤ 150 MB), `upload_session` przez serwer dla większych | B2, B4 |
| B2c | OneDrive: rejestracja Entra, OAuth, `approot`, przesyłanie przez serwer (§ 4.4a) | B2, B4 |
| B3 | wydarzenia: CRUD, folder na Dysku, cykl życia, `rotate-code`, okładka, `summary`, `stats` | B2 |
| B4 | gość: `public/events`, PIN, `uploads` → `complete` → `abort`, weryfikacja po wysłaniu, limity żądań | B3 |
| B5 | zadania w tle (auto-zamknięcie, **kasowanie tokenów po zamknięciu + 30 min**, kasowanie nieprzypiętych `PendingConnection` po 24 h, sprzątanie uploadów, codzienny test zdrowia) + powiadomienia `SendUserNotification` + konsument `UserDeleted` | B3 |
| B6 | miniatury przez proxy, usuwanie pliku | B3 |
| F1 | `data-access` + mocki e2e, trasy, `moduleGuard`, kafelek modułu na pulpicie | F0, B1 (mock wcześniej) |
| F2 | lista wydarzeń + stan pusty | F1, B3 |
| F3 | kreator (4 kroki, wybór chmury, OAuth z powrotem do kroku 2 z `pendingConnectionId`, folder, **test połączenia z wysyłką z przeglądarki**, blokada „Dalej” bez udanego testu), „Jak połączyć chmurę” z instrukcjami per chmura (desktop + mobile), QR, plakat, udostępnianie | F1, B2, B3 |
| F4 | szczegóły, karta „Połączenie z chmurą” (test, połącz ponownie), zamknij / archiwizuj / otwórz ponownie (przez połączenie + test) / przywróć / nowy link / usuń, banery, miniatury (tylko active), usuwanie pojedynczego zdjęcia (menu na miniaturze, AlertDialog „Usunąć z Dysku?”) | F2, B3, B6 |
| F5 | strona gościa + silnik wysyłania (IndexedDB, wznawianie, offline), PIN, stany błędów, desktop | F1, B4 |
| F6 | widoki mobile organizatora + PWA (skrót, `ngsw` bez cache API) + przegląd 390/768/1440 w obu motywach | F2–F5 |

Po każdym etapie backend dopisuje wpis do „Zmiany kontraktu” i status B, a frontend odhacza F (zasady z HANDOFF). Ręcznie, poza kodem (PODSUMOWANIE „Do zrobienia”): projekt Google Cloud i ekran zgody, rejestracja aplikacji w Microsoft Entra, aplikacja w Dropbox App Console (nazwy i logo FR-TECH zgodne z instrukcjami), sekret `PHOTODROP_SETTINGS`, baza i użytkownik produkcyjny, wpis w deploy, rozdział „Zbiórka zdjęć” w regulaminie i polityce prywatności.

### Testy, które muszą powstać

- Backend: test połączenia (każdy krok w stanie błędu, sprzątanie po porażce, `CONNECTION_NOT_TESTED`), reguła revoke (dwa aktywne wydarzenia na tym samym koncie Google – zamknięcie jednego nie psuje drugiego), kasowanie tokenu po zamknięciu + 30 min i wygasanie `PendingConnection`; walidacja układu pulpitu (nakładanie, granice, duplikaty, 409 przy starej `version`); cykl życia wydarzenia (wszystkie przejścia + niedozwolone); `closesAt` przez `TimeProvider`; limity urządzenia i PIN (5 prób, wygasanie); `complete` odrzuca zły rozmiar, typ i rodzica oraz usuwa plik (fake `IStorageProvider` per chmura); `SCOPE_MISMATCH`; tokeny nigdy w odpowiedziach (test serializacji DTO); obce wydarzenie → 404; konsument `UserDeleted` idempotentny; generator kodu (długość, alfabet, unikalność).
- Frontend: `place`/`findSpot`/`deriveMobile` (kolizje kaskadowe, granice, tryb mobile); menu ⋯ z klawiatury i komunikaty `aria-live`; pinezka w sidebarze ↔ pulpit (jeden stan); stan pusty; silnik wysyłania (wznowienie po przerwie, offline → online, odrzucenie za dużego pliku, limit urządzenia); trasy i guardy w `app.routes.spec.ts` (`/e/:code` publiczna, owner za `moduleGuard`); e2e: utworzenie wydarzenia na mocku, wysłanie zdjęcia na mocku Google, zamknięcie → strona gościa „Zbiórka zakończona”.

---

## 9. Decyzje do podjęcia (domyślnie obowiązuje pierwsza opcja)

| # | Pytanie | Domyślnie | Alternatywa |
|---|---|---|---|
| D1 | Jak przesyłać pliki? | **A tam, gdzie chmura pozwala** (Google, Dropbox ≤ 150 MB), **B dla OneDrive** (wymóg Microsoftu od 1.04.2027) i dużych plików Dropbox | B dla wszystkich: jednolity kod, sprawdzanie sygnatury pliku i możliwe usuwanie EXIF; kosztem transferu i obciążenia serwerów |
| D2 | Lokalizacja GPS w zdjęciach | zostaje | usuwanie (wymaga B albo obróbki w przeglądarce ze stratą jakości) |
| D3 | Baza | osobna baza `MyAppPhotoDrop` + osobny użytkownik DB na wspólnym serwerze | osobna instancja Postgresa (przy dużym ruchu) |
| D4 | Filmy | wyłączone domyślnie, organizator włącza (≤ 500 MB) | całkiem bez filmów w MVP |
| D5 | Które chmury | Google, Dropbox, OneDrive – w tej kolejności, każda włączana konfiguracją po teście; UI pokazuje tylko włączone | MVP tylko z Google, reszta później |
| D6 | Dane gości po archiwizacji | zostają do usunięcia wydarzenia | anonimizacja imion po 90 dniach od zamknięcia |
| D7 | Siatka pulpitu | własna implementacja na CSS grid + Angular CDK | biblioteka (np. gridstack) – wymaga sprawdzenia zgodności z Angular 22 i licencji |
| D8 | Dzwonek na stronie gościa | brak (strona jednorazowa) | dzwonek jak wszędzie (§ 4.6 SPEC) |

---

## 10. Przegląd kompletności (2026-12-06)

| Wymaganie użytkownika | Gdzie w makietach | Gdzie w specyfikacji | Status |
|---|---|---|---|
| Pulpit z kafelkami modułów, przypinanie z sidebara | `Main`, `Sidebar`, `MobileMenuPin` | § 1, § 2.1 | gotowe |
| Usunięcie nieistniejących opcji z sidebara | `Sidebar` (Pulpit, Zbiórka zdjęć, Administracja) | § 1 | gotowe |
| Kafelek: krótki opis + obrazek modułu | `ModuleArt`, `TileGrid` | § 2.1, § 2.4 | gotowe |
| Drag & drop na siatce, zmiana rozmiaru | `DashboardEdit`, `DashboardEditMobile`, `TileGrid` | § 2.1, § 2.4 | gotowe |
| Zapis układu, widoczny po ponownym wejściu | – | § 2.2 (Identity), § 2.4 (cache, offline, 409) | gotowe |
| Pusty pulpit: krótka instrukcja z obrazkiem | `DashboardEmpty`, `DashboardEmptyMobile` | § 2.1 | gotowe |
| Nowy moduł: wydarzenie, zbieranie zdjęć do chmury | `PhotoEvents*`, `EventCreate*`, `EventDetail*` | § 3 | gotowe |
| Konfiguracja chmury per wydarzenie (nie na stałe) | `EventCreateCloud`, `EventDetail` (karta połączenia) | § 3.1, § 4.2, § 4.3a, § 5.1 | gotowe |
| Test skonfigurowanego połączenia | `EventCreateTest`, `EventCreateTestFail`, `EventDetail` | § 4.7 | gotowe |
| Instrukcje per chmura | `CloudGuide*` | § 4.6 | gotowe |
| Kod QR + zwykły link | `EventCreateDone`, `EventDetail`, `QrPoster` | § 3.3 | gotowe |
| Goście wrzucają zdjęcia przez QR/link | `Guest*` | § 3.2, § 5.2 | gotowe |
| Zamknięcie / archiwizacja → QR nieaktywny | `EventClose`, `EventDetailClosed`, `GuestClosed` | § 3.1 | gotowe |
| Wszystkie widoki mobile + PWA | `*Mobile`, `Guest*`, `GuestOffline` | § 2.4, § 3.2, § 7 | gotowe |
| Nowy mikroserwis + własna baza | – | § 4.1, § 4.2 | gotowe |
| Bezpieczeństwo: dostęp tylko do swojego katalogu, brak kopii zdjęć | `Security` | § 4.3, § 6 | gotowe (do potwierdzenia w SPIKE B-0) |
| Opisy dla agentów backend / frontend | – | § 2.2–2.4, § 4–8 + HANDOFF | gotowe |

**Dopisane przy przeglądzie (bez osobnych makiet, wzór z istniejących komponentów):**
- usuwanie pojedynczego zdjęcia przez organizatora: menu ⋯ na miniaturze w „Ostatnio dodane” → AlertDialog „Usunąć zdjęcie z Dysku? Tej operacji nie cofniesz.” → `DELETE …/uploads/{uploadId}` (F4),
- ekran powrotu z OAuth z błędem: kreator krok 2 z komunikatem nad listą chmur (tabela kodów w § 4.6) i linkiem do instrukcji (F3),
- **ostrzeżenie o miejscu** w trakcie zbiórki: gdy codzienny test zwróci `LOW_SPACE`, powiadomienie w dzwonku + baner w szczegółach (B5, F4),
- **Administracja**: klucz `photo-drop` w „Dostęp do modułów” (ADMIN-PANEL), bez nowych ekranów,
- **obserwowalność**: metryki uploadów (rozpoczęte / zakończone / odrzucone per chmura), czas `complete`, błędy odświeżania tokenów, alert przy > 5% błędów w 15 min; logi bez nazw plików gości i bez URL-i sesji,
- **obciążenie**: wesele 150 gości × 30 zdjęć ≈ 4500 uploadów w kilka godzin ≈ 1–2 żądania/s do API (wariant A) – mieści się w jednej instancji; wariant B (OneDrive) to strumień ok. 4 MB na zdjęcie, więc przy dużej skali osobna pula instancji PhotoDrop dla `/chunks`,
- **kopie zapasowe**: baza PhotoDrop nie zawiera zdjęć, backup jak pozostałe bazy; klucze szyfrowania tokenów poza backupem bazy,
- **regulamin i polityka prywatności**: rozdział „Zbiórka zdjęć” (organizator = administrator danych gości, FR-TECH = podmiot przetwarzający, brak przechowywania zdjęć, czas przechowywania imion gości) – wymagane przez ekrany zgody Google / Microsoft / Dropbox (F5, ręcznie).

**Świadomie poza zakresem:** galeria zdjęć dla gości, moderacja przed zapisem, pobieranie ZIP z poziomu FR-TECH (organizator ma folder w swojej chmurze), więcej chmur niż trzy.
