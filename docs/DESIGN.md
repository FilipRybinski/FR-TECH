# FR-TECH design rules

The lasting rules of the FR-TECH look, kept from the designer's specification after all its screens were built (the mockups and the specification were removed on 2026-12-09; they are in git history before that date, folder `frontend/.fr-tech-design/`). Read this before building a new screen or e-mail. Screens that already exist are the reference for layout and texts: copy their patterns rather than inventing new ones.

## 1. Brand

- Fonts: **Inter** for text, **Space Grotesk** for headings and the logo (`frontend/libs/shared/theme/src/tokens/typography.css`).
- Icons: outline, Lucide style (stroke about 1.8, round caps).
- Logo mark: the letter **F made of six rounded tiles and a dot** on a 3 × 3 grid, viewBox 40 × 40, colours from `--logo-1` / `--logo-2`. In the app it is the `app-logo` component (`frontend/libs/shared/ui/src/lib/brand/logo.ts`); standalone files: `docs/images/logo-mark-themed.svg` (uses the CSS variables, embed inline), `logo-mark-light.svg`, `logo-mark-dark.svg`; favicon `frontend/apps/web/public/favicon.svg`.
- Wordmark: **FR** in the text colour + **-TECH** in `text-brand`, Space Grotesk 700, `letter-spacing: -0.02em`.

## 2. Theme

- Tokens live in `frontend/libs/shared/theme/src/tokens/` (`palette.css` raw colours, `semantic.css` purpose, `shape.css` radius, shadows and motion, `typography.css`). Names follow the shadcn/ui convention that zard/ui uses: change values, keep names. Every `*-foreground` is the text colour on its pair.
- Components use tokens only (`bg-background`, `text-muted-foreground`, `bg-primary`, `text-brand`, `border-border`...), never hex values.
- What the main tokens are for: `--background` page, `--card` cards and forms, `--soft` footers, the sign-in side panel and tab backgrounds, `--sidebar` panel sidebar, `--primary` main buttons (white text), `--brand` brand colour in text and links, `--accent` hover, active link and icon backgrounds, `--destructive` form errors, invalid field border and the error snackbar, `--success` / `--warning` snackbars.
- Dark mode is the `.dark` class on `<html>`, set before the first render (no light flash). Light, dark and system themes; the theme change is a View Transition cross-fade.
- Shape: buttons and fields 8–10 px radius, cards 12–16 px, pills 999 px; cards cast `--shadow-card`.

## 3. Responsiveness

- Mobile breakpoint **640 px**. Check every screen at 390, 768 and 1440 px, in both themes.
- Public navbar on mobile: logo, theme switch and a hamburger that opens a menu under the bar with the links and the call to action.
- Mobile: H1 about 38 px, 16 px side padding, cards and buttons stacked.
- Sign-in style screens (sign-in, registration, e-mail links): the left panel is hidden on mobile, a small logo sits above the form.
- Touch targets at least 44 px.

## 4. Accessibility

- Real `<button>`, `<a href>` and `<label for>`; `aria-label` on icon-only buttons.
- Theme switch: `role="switch"` + `aria-checked` in the sidebar, `aria-label` on the icon button.
- Visible focus (`--ring`); text contrast at least 4.5:1 in both themes.
- Status messages (loading, "check your inbox") in `role="status"`.

## 5. E-mails

Templates: `microservices/Mailer/Mailer.Infrastructure/Mailbox/Templates/` (Polish in the folder root, English in `en/`), Handlebars, each with an HTML and a `.txt` version sent together as `multipart/alternative`. This folder is now the source of truth; new templates follow the existing ones.

- Layout: tables with inline styles, 600 px wide (Gmail, Outlook, Apple Mail, phones). The logo is a table of coloured cells, not an image, so it shows even with images blocked. Clients that support `prefers-color-scheme` get the dark FR-TECH palette.
- `base` is the generic template for any message: `subject`, `preheader` (about 90 characters), optional `label`, `title`, optional `greeting`, `paragraphs` (a list of plain strings; the template wraps and encodes each one, so no markup is passed in), optional `cta_url` / `cta_label`, optional `note`, optional `warning_text` with `warning_url` / `warning_link_label`, `footer_reason`, optional `unsubscribe_url`. Shared by all templates: `year`, `app_url` / `app_url_label`. The sentences of the notices that use `base` (account notices) are not in C#: they are in `Mailbox/Resources/AccountNoticeMessages.resx` (English) and `AccountNoticeMessages.pl.resx` (Polish); the markup and the fixed words around them stay in the two `base` files.
- Subjects: "Potwierdź swój adres e-mail – FR-TECH", "Reset hasła – FR-TECH", "{notification_title} – FR-TECH".
- Links with tokens are single-use and state their validity in the text (`expires_in`).
- Anything a user wrote is escaped: `{{ }}`, never `{{{ }}}`.
- Notification e-mails go only to accounts with the e-mail consent on and always carry `unsubscribe_url`.
