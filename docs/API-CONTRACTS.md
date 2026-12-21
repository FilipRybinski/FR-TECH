# API contracts: types and schemas generated from the backend

The frontend does not rewrite the types and Zod schemas of backend responses by hand. It generates them from the OpenAPI description, which the backend creates from its C# records.

```
C# records (X.Core/DTO, commands and requests)
  └─ npm run api:spec      → frontend/openapi/<service>.json
       └─ npm run api:generate → frontend/libs/shared/util-api-contracts/src/generated/<service>/{types,zod}.gen.ts
            └─ import type { AccountDto } from '@fr-tech/shared/util-api-contracts/identity/types'
               import { zAccountDto } from '@fr-tech/shared/util-api-contracts/identity/zod'
```

Run the commands in `frontend/`. None of them has a list of services: everything follows from the configuration.

| Command                | What it does                                                                                                                                                                                                                                                                                                  |
| ---------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `npm run api:spec`     | `dotnet build ../FrTech.sln -p:OpenApiGenerateDocuments=true`. The document is written by every `*.Api` project that has `OpenApiDocumentsDirectory` in its csproj (package `Microsoft.Extensions.ApiDescription.Server`); the file name is the project name without `.Api`, in lowercase. It needs neither a database nor RabbitMQ. |
| `npm run api:generate` | `openapi-ts`: `openapi-ts.config.ts` takes every `openapi/*.json` and writes types and Zod Mini schemas to `src/generated/<service>/`. The directory is cleaned on every run.                                                                                                                   |

A new service for the frontend: in its `X.Api.csproj` add the `Microsoft.Extensions.ApiDescription.Server` package and the same `PropertyGroup` as in `Identity.Api.csproj` (`OpenApiGenerateDocuments`, `OpenApiDocumentsDirectory`, `OpenApiGenerateDocumentsOptions`). Nothing more: `api:spec` and `api:generate` will find it, and the path `@fr-tech/shared/util-api-contracts/<service>/types` works right away (wildcard in `tsconfig.base.json`).

## Rules

- **Backend.** After changing an endpoint, a response or request record, run `npm run api:spec && npm run api:generate` and include the changed `openapi/*.json` and `src/generated/` in the same change. The entry in HANDOFF "Contract changes" stays: it describes the change and the error codes.
- **Response nullability.** The backend always writes every field, including `null`, so every field in a response is required. `string?` gives `string | null` (`z.nullable`), not an optional field. Exception: a field with `[JsonIgnore(Condition = WhenWritingNull)]` is optional. The C# type is the contract: `?` only where the value really can be empty. A reference `ActorDto? Actor` is nullable too (`allOf` + `nullable`).
- **Request nullability.** The request body is written by the client, so in schemas used as a body (including nested ones) a field with `?` is optional (`?: T | null`), and a field without `?` is required (`OptionalNullableRequestMembersFilter`).
- **Fixed set of values.** Mark a `string` field with a few allowed values with `[property: AllowedValues("light", "dark")]` (constants instead of literals, when they exist). In OpenAPI it becomes an `enum`, in the frontend a union and `z.enum([...])`. The JSON stays a plain string. In request records the set is checked by a FluentValidation rule (it has an error code). `AllowedValues` would additionally trigger MVC model validation there.
- **Numbers.** `int` and `long` have `integer` without a format in the description (`z.int()`, `number`): sizes in bytes fit in 2^53, and `int64` would give `bigint` in Zod.
- **Alternate response shapes and SSE events.** A type that no action returns directly (the second SignIn response: `SignInStepDto`; bell event payloads) is added with the `[OpenApiSchema(typeof(X))]` attribute on the action or controller (`Shared.Infrastructure.Documentation`).
- **Frontend.** Parse responses with the generated schema (`zAccountDto.parse(body)`), and use the types directly (`AccountDto`, `AdminUserListItemDto['status']`). Do not copy them and do not create aliases. Only what is not in OpenAPI stays hand-written: the error body `{ code, reason }` / `VALIDATION_FAILED`, form schemas and frontend-only types (e.g. `AccountActionOutcome`, list filters).
- **Do not edit** `libs/shared/util-api-contracts/src/generated/` by hand. The directory is not formatted with Prettier or linted (`.prettierignore`, `eslint.config.mjs`), and Knip does not check it for unused exports.
- **Internal endpoints** (`…/internal/…`, `Internal` policy) are removed from the description (`HideInternalEndpointsFilter`).
- **Mocks and fixtures** must satisfy the contract (`id` is a UUID, because in C# it is a `Guid`; all response fields, including `null`). Type them with the generated type (`const account: AccountDto = …`, in e2e `json(route, 200, { … } satisfies PhotoEventPageDto)`): `npm run check` also runs the `web-e2e` typecheck, so a backend change shows up at compile time.

## Sign in with an e-mail code (Identity)

| Request | Successful response | Other responses |
| --- | --- | --- |
| `POST /Identity/SignIn/Code/Request { email }` | 204 with no body. The account and delivery decision are checked in the background. | 400 `VALIDATION_FAILED` for invalid input. 429 `TOO_MANY_ATTEMPTS` with `Retry-After` while the e-mail-code counter is locked or at the Gateway's send limit. |
| `POST /Identity/SignIn/Code { email, code, rememberMe? }` | The same session or next step as password sign-in. Two-step verification still requires completing the challenge. | 400 `VALIDATION_FAILED` for invalid input or `INVALID_SIGN_IN_CODE` for a rejected code. 429 `TOO_MANY_ATTEMPTS` with `Retry-After` while the e-mail-code counter is locked or at the Gateway's verification limit. |

Identity scopes the e-mail-code counter to the account's known browser or the address shared by other browsers. A password lockout leaves e-mail-code and password-reset requests available. A successful `POST /Identity/ResetPassword` for an account without 2FA replaces the `browser_id` cookie after committing the change. It returns 204 and creates no session.

Mailer obtains the code through Identity's private `SignInCodeIssuerRpc.IssueSignInCode` endpoint. The call accepts the account and request IDs and requires the dedicated Mailer credential. Identity supplies the current recipient, language and deadline from its own data. An unknown, expired, used or ineligible request returns an empty reply. A request can issue a code once.

## Sign up through the mailbox (Identity)

| Request | Successful response | Other responses |
| --- | --- | --- |
| `POST /Identity/SignUp { email, language? }` | 204 with no body. A background worker decides which e-mail to send from the account state. | 400 `VALIDATION_FAILED`, 429 `TOO_MANY_ATTEMPTS` with `Retry-After` at the network limit, or 503 `SIGN_UP_UNAVAILABLE` while disabled. |
| `POST /Identity/SignUp/Complete { token, password, acceptTerms, termsVersion, language? }` | 204 with no body or session cookies. Login follows separately. | 400 `VALIDATION_FAILED` or `InvalidAccountLink`, 409 `TERMS_CHANGED` without using the ticket, or 429 at the activation limit. |

Mailer calls the private `SignInCodeIssuerRpc.IssueSignUpLink` using its existing dedicated credential and the queued request ID. Identity returns the current recipient, language and complete URL only for an eligible ticket. Each new issue replaces the older secret. The link opens `/complete-sign-up#token=?`. The two retired confirmation endpoints return 404 from Gateway. Administrator resend requests go through the registration worker.

## Example: end reminder (PhotoDrop)

`PUT /PhotoDrop/events/{id}/end-reminder` takes `EndReminderRequest { enabled }` (required: a missing field is 400) and returns the whole `PhotoEventDto`, whose `endReminder` is `EndReminderDto { enabled, status: 'off' | 'scheduled' | 'sent', scheduledFor, sentAt }` (`scheduledFor` only while `scheduled`, `sentAt` only when `sent`). Errors: 409 `END_REMINDER_UNAVAILABLE` (enabling without a future end date, on a closed collection or after the reminder was sent), 409 `EVENT_ARCHIVED`, 404 for a collection of another user. Switching off after the reminder was sent is accepted and changes nothing (`status` stays `sent`). The reminder is never sent to guests and carries no address in any response.

## PhotoDrop: owner gallery, preview, bulk delete and edit (final queue)

| Endpoint | Contract | Notes |
| --- | --- | --- |
| `GET /PhotoDrop/events?status=all\|active\|ended` | `status` filter; `ended` = closed and archived | Unknown value: 400 `VALIDATION_FAILED`. |
| `GET /PhotoDrop/events/{id}/uploads` | `UploadDto` has `fileName` (from `OriginalName`) and `completedAt` | Added fields only; the names are text, never HTML. |
| `GET /PhotoDrop/events/{id}/uploads/{uploadId}/preview` | Larger Drive thumbnail (s1600) | Only for a ready upload of an active event; `no-store`; the original is never served. |
| Bulk delete of uploads | At most 100 unique ids | Partial result: each record is either deleted or reported with its error. |
| Edit of an existing collection | PIN change or disable invalidates guest tokens at once (`pinStamp`) | Folder change: guests get `STORAGE_CHANGED`. |

The generated contract files for PhotoDrop under `libs/shared/util-api-contracts/src/generated/photodrop/` contain the new upload fields. Run `npm run api:spec && npm run api:generate` again if the backend DTOs change after this note. The regeneration was not re-run for this note.

## Example: notification inbox (Notification)

`GET /Notification/inbox?status=all|unread&cursor=&limit=` returns `NotificationPageDto { items: NotificationDto[], nextCursor }` with the signed-in user's visible product updates, public announcements and personal messages, newest first. `status` defaults to `all` and `limit` to 20 (clamped to 1..50). An unknown status returns 400 `VALIDATION_FAILED` and echoes at most 32 characters. A malformed cursor returns 400. The response is `Cache-Control: no-store`.

- **Single item.** `POST /Notification/{id}/read` marks it read, `DELETE /Notification/{id}` hides it, and `POST /Notification/{id}/restore` brings it back. Each returns 204, including safe repeats. A foreign, missing, withdrawn or expired id gets the same 404 `NOT_FOUND` with no state change.
- **Bulk hide.** `DELETE /Notification?filter=all|updates|messages` hides up to 500 of the caller's newest visible items in that tab and returns `DeletedIdsDto { deletedIds }`.
- **Bulk restore.** `POST /Notification/restore { ids }` accepts up to 500 ids and returns `RestoredIdsDto { restoredIds }`. It ignores duplicates, and a larger request returns 400 with `TOO_MANY_ITEMS`.

All endpoints use policy `External` (guest 401). Hide and restore touch only the caller's state. The administrator's "Wysłane" list is unchanged, and the bell and inbox exclude hidden items. Each bulk response lists only ids actually changed by that call. PostgreSQL determines those ids in the write statement, so parallel hides or restores of the same item publish one SSE event per change. The API has no "mark as unread" operation. See `microservices-tests/permission-proof/` for the live checks.

`NotificationApi.listInbox(status, cursor)` parses the page with `zNotificationPageDto`, and `inboxQueryOptions` keeps one infinite query per status under `['notifications', 'inbox', status]`.

## State

All data-access libraries (`account`, `auth`, `admin`, `notifications`, `photo-drop`, `dashboard/data-access-layout`, `shared/data-access-feature-flags`) and the e2e mocks use the generated contracts (2026-12-08).

## Why Hey API

I compared Hey API and Orval (2026-12-08). Hey API has confirmed support for Zod Mini (`compatibilityVersion: 'mini'`, since 0.80), which the frontend relies on. I did not find Zod Mini in the Orval documentation. We generate only types and schemas: the HTTP clients stay hand-written in data-access (interceptors, `errorToast`, TanStack Query options), because the Angular client in Hey API is in beta. The version is pinned exactly (`-E`), because Hey API has 0.x versions and changes the output between releases: update it deliberately and review the `src/generated/` diff.
