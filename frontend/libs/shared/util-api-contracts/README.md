# @fr-tech/shared/util-api-contracts

TypeScript types and Zod Mini schemas generated from the backend's OpenAPI documents, one folder per service. Import per file: `@fr-tech/shared/util-api-contracts/<service>/types` (types) and `/<service>/zod` (`z*` schemas). Do not edit `src/generated/`: run `npm run api:spec` (backend → `openapi/*.json`) and `npm run api:generate` from `frontend/`. Rules: `docs/API-CONTRACTS.md`.
