#!/usr/bin/env bash
# Aligns an existing PhotoDrop database with the Initial migration that was rewritten in place
# (same migration id, so EF treats the database as up to date but it lacks the newer columns).
#
#   bash scripts/align-photodrop.sh                 # local Docker stack (container fr-tech-local-postgres-1, DB FrTechPhotoDrop)
#   DB=OtherDb bash scripts/align-photodrop.sh      # another database in the same container
#   BACKUP_DIR=/path bash scripts/align-photodrop.sh
#
# Steps: 1) pg_dump backup (custom format, restore with pg_restore), 2) add Uploads.FolderId and EventStorages.Previous*,
# 3) backfill Uploads.FolderId (current folder when the upload is not older than the storage connection, otherwise '' and reported), 4) swap the index. All in one transaction,
# idempotent (a second run changes nothing). Data is preserved. Stop PhotoDrop first if it is running against this DB.
set -euo pipefail

CONTAINER="${CONTAINER:-fr-tech-local-postgres-1}"
DB="${DB:-FrTechPhotoDrop}"
PGUSER_NAME="${PGUSER_NAME:-postgres}"
BACKUP_DIR="${BACKUP_DIR:-$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)/.align-backups}"

psql_db() { docker exec -i "$CONTAINER" psql -U "$PGUSER_NAME" -d "$DB" -v ON_ERROR_STOP=1 "$@"; }

if ! docker exec "$CONTAINER" psql -U "$PGUSER_NAME" -d "$DB" -Atc "select 1" >/dev/null 2>&1; then
  echo "Cannot reach database $DB in container $CONTAINER" >&2
  exit 1
fi
if [ "$(psql_db -Atc "select to_regclass('public.\"Uploads\"') is not null")" != "t" ]; then
  echo "Table Uploads does not exist in $DB: nothing to align (start PhotoDrop once to create the schema)." >&2
  exit 1
fi

mkdir -p "$BACKUP_DIR"
STAMP="$(date +%Y%m%d-%H%M%S)"
BACKUP="$BACKUP_DIR/$DB-before-align-$STAMP.dump"
docker exec "$CONTAINER" pg_dump -U "$PGUSER_NAME" -Fc "$DB" > "$BACKUP"
[ -s "$BACKUP" ] || { echo "Backup is empty, aborting." >&2; exit 1; }
echo "Backup: $BACKUP"

psql_db <<'SQL'
BEGIN;

ALTER TABLE "EventStorages" ADD COLUMN IF NOT EXISTS "PreviousFolderId" character varying(512) NULL;
ALTER TABLE "EventStorages" ADD COLUMN IF NOT EXISTS "PreviousFolderName" character varying(200) NULL;
ALTER TABLE "EventStorages" ADD COLUMN IF NOT EXISTS "PreviousFolderWebUrl" character varying(1000) NULL;
ALTER TABLE "EventStorages" ADD COLUMN IF NOT EXISTS "PreviousFolderChangedAt" timestamp without time zone NULL;

ALTER TABLE "Uploads" ADD COLUMN IF NOT EXISTS "FolderId" character varying(512) NULL;
-- The old schema did not record the folder of an upload. EventStorages.ConnectedAt changes on every (re)connect or folder
-- replacement, so an upload created at or after ConnectedAt certainly went to the current folder. An older upload may have
-- gone to a previous folder: it is NOT guessed, it gets '' (kept and counted, hidden from the current folder's gallery).
UPDATE "Uploads" u
   SET "FolderId" = s."FolderId"
  FROM "EventStorages" s
 WHERE s."EventId" = u."EventId" AND u."FolderId" IS NULL AND u."CreatedAt" >= s."ConnectedAt";
UPDATE "Uploads" SET "FolderId" = '' WHERE "FolderId" IS NULL;
ALTER TABLE "Uploads" ALTER COLUMN "FolderId" SET NOT NULL;

DROP INDEX IF EXISTS "IX_Uploads_EventId_Status_CreatedAt";
CREATE INDEX IF NOT EXISTS "IX_Uploads_EventId_FolderId_Status_CreatedAt"
    ON "Uploads" ("EventId", "FolderId", "Status", "CreatedAt");

COMMIT;
SQL

echo "Result:"
psql_db -Atc "select 'Uploads with unknown folder (empty FolderId, check by hand): ' || count(*) from \"Uploads\" where \"FolderId\" = ''"
psql_db -Atc "select 'Uploads: ' || count(*) from \"Uploads\""
psql_db -Atc "select 'Uploads with a FolderId different from the folder of their event: ' || count(*) from \"Uploads\" u join \"EventStorages\" s on s.\"EventId\" = u.\"EventId\" where u.\"FolderId\" <> '' and u.\"FolderId\" <> s.\"FolderId\""
echo "Done. Restart PhotoDrop."
