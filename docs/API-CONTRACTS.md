# API contracts: types and schemas generated from the backend

The frontend does not rewrite the types and Zod schemas of backend responses by hand. It generates them from the OpenAPI description, which the backend creates from its C# records.

```
C# records (X.Core/DTO, commands and requests)
  └─ npm run api:spec      → frontend/openapi/<service>.json
       └─ npm run api:generate → frontend/libs/shared/util-api-contracts/src/generated/<service>/{types,zod}.gen.ts
            └─ import type { AccountDto } from '@myapp/shared/util-api-contracts/identity/types'
               import { zAccountDto } from '@myapp/shared/util-api-contracts/identity/zod'
```

Run the commands in `frontend/`. None of them has a list of services: everything follows from the configuration.

| Command                | What it does                                                                                                                                                                                                                                                                                                  |
| ---------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `npm run api:spec`     | `dotnet build ../MyApp.sln -p:OpenApiGenerateDocuments=true`. The document is written by every `*.Api` project that has `OpenApiDocumentsDirectory` in its csproj (package `Microsoft.Extensions.ApiDescription.Server`); the file name is the project name without `.Api`, in lowercase. It needs neither a database nor RabbitMQ. |
| `npm run api:generate` | `openapi-ts`: `openapi-ts.config.ts` takes every `openapi/*.json` and writes types and Zod Mini schemas to `src/generated/<service>/`. The directory is cleaned on every run.                                                                                                                   |

A new service for the frontend: in its `X.Api.csproj` add the `Microsoft.Extensions.ApiDescription.Server` package and the same `PropertyGroup` as in `Identity.Api.csproj` (`OpenApiGenerateDocuments`, `OpenApiDocumentsDirectory`, `OpenApiGenerateDocumentsOptions`). Nothing more: `api:spec` and `api:generate` will find it, and the path `@myapp/shared/util-api-contracts/<service>/types` works right away (wildcard in `tsconfig.base.json`).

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

## Example: end reminder (PhotoDrop)

`PUT /PhotoDrop/events/{id}/end-reminder` takes `EndReminderRequest { enabled }` (required: a missing field is 400) and returns the whole `PhotoEventDto`, whose `endReminder` is `EndReminderDto { enabled, status: 'off' | 'scheduled' | 'sent', scheduledFor, sentAt }` (`scheduledFor` only while `scheduled`, `sentAt` only when `sent`). Errors: 409 `END_REMINDER_UNAVAILABLE` (enabling without a future end date, on a closed collection or after the reminder was sent), 409 `EVENT_ARCHIVED`, 404 for a collection of another user. Switching off after the reminder was sent is accepted and changes nothing (`status` stays `sent`). The reminder is never sent to guests and carries no address in any response.

## Example: notification inbox (Notification)

`GET /Notification/inbox?status=all|unread&cursor=&limit=` (policy `External`, a guest gets 401) returns `NotificationPageDto { items: NotificationDto[], nextCursor }`: everything visible to the signed-in user (product updates, public announcements and administrator messages addressed to them), newest first. `status` defaults to `all`, `limit` to 20 (clamped to 1..50). Errors: 400 `VALIDATION_FAILED` for an unknown `status` (the rejected value is echoed back cut to 32 characters), 400 for a malformed `cursor`. The response is `Cache-Control: no-store`. Marking a message read reuses `POST /Notification/{id}/read`. Hiding is per account: `DELETE /Notification/{id}` hides one item for the caller only (204; repeating it is also 204) and `POST /Notification/{id}/restore` brings it back (204, idempotent); the bulk `DELETE /Notification` and `POST /Notification/restore { ids }` stay. All of them are policy `External` (guest 401), touch only the caller's own state and never the notification itself, so the administrator's "Wysłane" list is unchanged. An id that is another user's personal message, does not exist, is withdrawn or expired gives the same 404 `NOT_FOUND` with no state change. Hidden items are not counted by the bell or the inbox. There is no "mark as unread" endpoint. Proof: `microservices-tests/permission-proof/`. On the frontend: `NotificationApi.listInbox(status, cursor)` parses the page with `zNotificationPageDto`, and `inboxQueryOptions` keeps one infinite query per status under `['notifications', 'inbox', status]`.

## State

All data-access libraries (`account`, `auth`, `admin`, `notifications`, `photo-drop`, `dashboard/data-access-layout`, `shared/data-access-feature-flags`) and the e2e mocks use the generated contracts (2026-12-08).

## Why Hey API

I compared Hey API and Orval (2026-12-08). Hey API has confirmed support for Zod Mini (`compatibilityVersion: 'mini'`, since 0.80), which the frontend relies on. I did not find Zod Mini in the Orval documentation. We generate only types and schemas: the HTTP clients stay hand-written in data-access (interceptors, `errorToast`, TanStack Query options), because the Angular client in Hey API is in beta. The version is pinned exactly (`-E`), because Hey API has 0.x versions and changes the output between releases: update it deliberately and review the `src/generated/` diff.
