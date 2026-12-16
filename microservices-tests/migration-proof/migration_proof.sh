#!/usr/bin/env bash
# Migration proof for the five service contexts (Identity, ActionTokens, PhotoDrop, Notification, Mailer).
#
# Each context has exactly ONE generated migration named "Initial" (until the first deployment; see the rule in
# .claude/skills/backend-data/SKILL.md). For every context this script checks, on THROW-AWAY databases:
#   1. exactly one migration exists and its name ends with _Initial;
#   2. `dotnet ef migrations has-pending-model-changes` exits 0 (the migration matches the model);
#   3. Up on an empty database works; the catalog listing is saved;
#   4. Down to 0 leaves no table, sequence, view, function or type of ours (the empty history table may stay);
#   5. Up again gives an identical catalog listing;
#   6. optional COMPARE_REF=<git revision>: the schema built from the OLD migrations of that revision has an identical
#      catalog listing (the allow-list of differences is EMPTY), and the normalised `pg_dump --schema-only` text is
#      compared and saved as well.
# The catalog listing covers columns (type, nullability, default, identity, generated, collation), constraints, indexes,
# sequences with options, views, functions, triggers, types and extensions. __EFMigrationsHistory is excluded.
# The script fails on an unexpected difference, on a failed command and on an empty listing.
#
#   bash microservices-tests/migration-proof/migration_proof.sh | tee result.txt
#   COMPARE_REF=<sha> EVIDENCE_DIR=<dir> bash microservices-tests/migration-proof/migration_proof.sh
#
# Database: by default the script starts its own throw-away postgres:17 container (no volume) and removes it at exit.
# PG=<container> uses another container, but never the local stack's postgres (fr-tech-local-postgres-1): refused.
# Needs docker, the .NET SDK, `dotnet ef`, node and git.
set -uo pipefail

# These values only construct the EF design-time host; no service uses them at runtime.
export ASPNETCORE_ENVIRONMENT=Development
export SignInCodeIssuerAuthorizationConfiguration__SigningKey
SignInCodeIssuerAuthorizationConfiguration__SigningKey="$(node -p "require('node:crypto').randomBytes(32).toString('base64')")" || exit 1

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
SERVICES="Identity ActionTokens PhotoDrop Notification Mailer"
COMPARE_REF="${COMPARE_REF:-}"
EVIDENCE_DIR="${EVIDENCE_DIR:-}"
WORK="$(mktemp -d)"
FAILED=0
OWN_PG=""
PG="${PG:-}"

if [ "$PG" = "fr-tech-local-postgres-1" ]; then echo "FAIL  refusing to use the local stack's postgres"; exit 1; fi
if [ -z "$PG" ]; then
  PG="migproof-pg-$$"
  OWN_PG="$PG"
  docker run -d --rm --name "$PG" -e POSTGRES_PASSWORD=proof postgres:17 >/dev/null || { echo "FAIL  start postgres"; exit 1; }
fi

cleanup() {
  [ -n "$OWN_PG" ] && docker rm -f "$OWN_PG" >/dev/null 2>&1
  rm -rf "$WORK"
}
trap cleanup EXIT

psqlc() { docker exec -i "$PG" psql -U postgres -X -q -At -v ON_ERROR_STOP=1 "$@"; }
fail() { echo "FAIL  $1"; FAILED=1; }
pass() { echo "PASS  $1"; }

# the image restarts once during initialisation: wait until a query works twice in a row
for i in $(seq 1 60); do psqlc -c "select 1" >/dev/null 2>&1 && sleep 2 && psqlc -c "select 1" >/dev/null 2>&1 && break; sleep 1; done
psqlc -c "select 1" >/dev/null 2>&1 || { echo "FAIL  postgres is not ready"; exit 1; }

cat > "$WORK/catalog.sql" <<'SQL'
select 'COL '||c.table_name||'.'||c.column_name||' type='||c.data_type||'/'||c.udt_name||' len='||coalesce(c.character_maximum_length::text,'')||' prec='||coalesce(c.numeric_precision::text,'')||' null='||c.is_nullable||' def='||coalesce(c.column_default,'')||' ident='||c.is_identity||'/'||coalesce(c.identity_generation,'')||' gen='||c.is_generated||'/'||coalesce(c.generation_expression,'')||' coll='||coalesce(c.collation_name,'')
from information_schema.columns c where c.table_schema='public' and c.table_name<>'__EFMigrationsHistory'
union all
select 'CON '||cl.relname||'.'||co.conname||' '||pg_get_constraintdef(co.oid) from pg_constraint co join pg_class cl on cl.oid=co.conrelid join pg_namespace n on n.oid=cl.relnamespace where n.nspname='public' and cl.relname<>'__EFMigrationsHistory'
union all
select 'IDX '||indexname||' '||indexdef from pg_indexes where schemaname='public' and tablename<>'__EFMigrationsHistory'
union all
select 'SEQ '||sequencename||' '||data_type::text||' start='||start_value||' min='||min_value||' max='||max_value||' inc='||increment_by||' cycle='||cycle||' cache='||cache_size from pg_sequences where schemaname='public'
union all
select 'VIEW '||viewname||' '||definition from pg_views where schemaname='public'
union all
select 'FUNC '||p.proname||' '||pg_get_functiondef(p.oid) from pg_proc p join pg_namespace n on n.oid=p.pronamespace where n.nspname='public'
union all
select 'TRG '||pg_get_triggerdef(t.oid) from pg_trigger t join pg_class c on c.oid=t.tgrelid join pg_namespace n on n.oid=c.relnamespace where n.nspname='public' and not t.tgisinternal
union all
select 'TYPE '||t.typname||' '||t.typtype::text from pg_type t join pg_namespace n on n.oid=t.typnamespace where n.nspname='public' and t.typtype in ('e','d','c') and not exists (select 1 from pg_class c where c.reltype=t.oid)
union all
select 'EXT '||extname from pg_extension
order by 1;
SQL
cat > "$WORK/order.sql" <<'SQL'
select c.relname||'.'||a.attnum||' '||a.attname from pg_attribute a join pg_class c on c.oid=a.attrelid join pg_namespace n on n.oid=c.relnamespace
where n.nspname='public' and c.relkind='r' and c.relname<>'__EFMigrationsHistory' and a.attnum>0 and not a.attisdropped order by 1;
SQL
cat > "$WORK/leftovers.sql" <<'SQL'
select 'table '||relname from pg_class c join pg_namespace n on n.oid=c.relnamespace where n.nspname='public' and relkind in ('r','p','v','m','S','f') and relname<>'__EFMigrationsHistory'
union all select 'function '||proname from pg_proc p join pg_namespace n on n.oid=p.pronamespace where n.nspname='public'
union all select 'type '||typname from pg_type t join pg_namespace n on n.oid=t.typnamespace where n.nspname='public' and typtype in ('e','d','c') and not exists (select 1 from pg_class c where c.reltype=t.oid);
SQL

listing() { # db, out
  psqlc -d "$1" -f - < "$WORK/catalog.sql" > "$2" 2>"$WORK/err.txt" || { fail "catalog listing of $1"; cat "$WORK/err.txt"; return 1; }
  [ -s "$2" ] || { fail "catalog listing of $1 is EMPTY"; return 1; }
}
dump() { # db, out : normalised pg_dump --schema-only (comments dropped, trailing commas removed, lines sorted: physical column order is reported separately)
  docker exec "$PG" pg_dump -U postgres -s --no-owner --no-privileges "$1" 2>"$WORK/err.txt" \
    | grep -v -E '^(--|\\restrict|\\unrestrict|SET |SELECT pg_catalog\.set_config)' | grep -v -E '^\s*$' | grep -v '__EFMigrationsHistory' | sed -E 's/,$//' | LC_ALL=C sort > "$2"
  [ -s "$2" ] || { fail "pg_dump of $1 is empty"; cat "$WORK/err.txt"; return 1; }
}
new_db() { psqlc -c "DROP DATABASE IF EXISTS \"$1\" WITH (FORCE)" -c "CREATE DATABASE \"$1\"" >/dev/null || fail "create $1"; }
apply() { # db, file, what
  if psqlc -d "$1" -f - < "$2" >/dev/null 2>"$WORK/err.txt"; then pass "applied: $3"; else fail "applied: $3"; cat "$WORK/err.txt"; return 1; fi
}
ef() { # tree, service, args...
  local tree="$1" svc="$2"; shift 2
  ( cd "$tree/microservices" && dotnet ef "$@" -p "$svc/$svc.Infrastructure" -s "$svc/$svc.Api" --context "${svc}DbContext" --no-build )
}
script_of() { # tree, service, out, from, [to]
  local tree="$1" svc="$2" out="$3"; shift 3
  ef "$tree" "$svc" migrations script "$@" -o "$out" >/dev/null 2>"$WORK/ef.txt" || { fail "generate script $svc $*"; cat "$WORK/ef.txt"; return 1; }
  sed -i '1s/^\xEF\xBB\xBF//' "$out"
  [ -s "$out" ] || { fail "script $svc $* is empty"; return 1; }
}
build_all() { # tree
  for s in $SERVICES; do
    ( cd "$1/microservices" && dotnet build "$s/$s.Api" -nologo -v q >/dev/null ) || { fail "build $s in $1"; return 1; }
  done
}

echo "== migration proof $(date -u +%FT%TZ)  commit: $(git -C "$ROOT" rev-parse --short HEAD)  dirty: $(git -C "$ROOT" status --porcelain -- microservices | wc -l) files"
echo "postgres: $(psqlc -c 'show server_version')   dotnet: $(dotnet --version)   dotnet-ef: $(dotnet ef --version 2>/dev/null | tail -1)"
echo "compare ref: ${COMPARE_REF:-none}"
echo "building the five API projects (incremental)..."
build_all "$ROOT" || exit 1

OLDTREE=""
if [ -n "$COMPARE_REF" ]; then
  OLDTREE="$WORK/oldtree"; mkdir -p "$OLDTREE"
  echo "extracting $COMPARE_REF with git archive and building it..."
  git -C "$ROOT" archive "$COMPARE_REF" | tar -x -C "$OLDTREE" || { echo "FAIL  git archive $COMPARE_REF"; exit 1; }
  build_all "$OLDTREE" || exit 1
fi
[ -n "$EVIDENCE_DIR" ] && mkdir -p "$EVIDENCE_DIR"

for svc in $SERVICES; do
  low="$(echo "$svc" | tr '[:upper:]' '[:lower:]')"
  echo
  echo "---- $svc"
  mdir="$ROOT/microservices/$svc/$svc.Infrastructure/DAL/Migrations"
  files="$(ls "$mdir" 2>/dev/null | grep -E '^[0-9]{14}_.*\.cs$' | grep -v 'Designer\.cs$')"
  count="$(echo "$files" | grep -c . )"
  name="$(echo "$files" | head -1 | sed 's/\.cs$//')"
  if [ "$count" = 1 ] && [[ "$name" == *_Initial ]]; then pass "exactly one migration: $name"; else fail "expected exactly one *_Initial migration, found $count ($name)"; continue; fi

  if ef "$ROOT" "$svc" migrations has-pending-model-changes >"$WORK/pending.txt" 2>&1; then pass "no pending model changes"; else fail "pending model changes"; cat "$WORK/pending.txt"; fi

  script_of "$ROOT" "$svc" "$WORK/${low}_up.sql" 0 "$name" || continue
  script_of "$ROOT" "$svc" "$WORK/${low}_down.sql" "$name" 0 || continue
  echo "scripts: up $(wc -l < "$WORK/${low}_up.sql") lines, down $(wc -l < "$WORK/${low}_down.sql") lines"

  db="new_$low"
  new_db "$db"
  apply "$db" "$WORK/${low}_up.sql" "Up on an empty database" || continue
  listing "$db" "$WORK/${low}_new1.txt" || continue
  psqlc -d "$db" -f - < "$WORK/order.sql" > "$WORK/${low}_order_new.txt"
  echo "catalog entries: $(wc -l < "$WORK/${low}_new1.txt")"

  apply "$db" "$WORK/${low}_down.sql" "Down to 0" || continue
  left="$(psqlc -d "$db" -f - < "$WORK/leftovers.sql")"
  if [ -z "$left" ]; then pass "Down leaves no table, sequence, view, function or type"; else fail "Down left objects: $(echo "$left" | tr '\n' ' ')"; fi
  hist="$(psqlc -d "$db" -c 'select count(*) from "__EFMigrationsHistory"' 2>&1)"
  if [ "$hist" = 0 ]; then pass "history is empty after Down"; else fail "history has $hist rows after Down"; fi

  apply "$db" "$WORK/${low}_up.sql" "Up again" || continue
  listing "$db" "$WORK/${low}_new2.txt" || continue
  if diff -q "$WORK/${low}_new1.txt" "$WORK/${low}_new2.txt" >/dev/null; then pass "Up / Down / Up gives an identical catalog listing"; else fail "listing differs after Up again"; diff "$WORK/${low}_new1.txt" "$WORK/${low}_new2.txt"; fi
  dump "$db" "$WORK/${low}_dump_new.txt"

  if [ -n "$COMPARE_REF" ]; then
    script_of "$OLDTREE" "$svc" "$WORK/${low}_old.sql" 0 || continue
    odb="old_$low"
    new_db "$odb"
    apply "$odb" "$WORK/${low}_old.sql" "old migrations of $COMPARE_REF" || continue
    listing "$odb" "$WORK/${low}_old.txt" || continue
    dump "$odb" "$WORK/${low}_dump_old.txt"
    psqlc -d "$odb" -f - < "$WORK/order.sql" > "$WORK/${low}_order_old.txt"
    oldn="$(psqlc -d "$odb" -c 'select count(*) from "__EFMigrationsHistory"')"
    echo "old history rows: $oldn, old catalog entries: $(wc -l < "$WORK/${low}_old.txt")"
    if diff "$WORK/${low}_old.txt" "$WORK/${low}_new1.txt" >"$WORK/${low}_catdiff.txt"; then pass "old vs new catalog listing IDENTICAL (allow-list: empty)"; else fail "old vs new catalog listing differs"; cat "$WORK/${low}_catdiff.txt"; fi
    if diff "$WORK/${low}_dump_old.txt" "$WORK/${low}_dump_new.txt" >"$WORK/${low}_dumpdiff.txt"; then pass "old vs new normalised pg_dump --schema-only IDENTICAL"; else fail "pg_dump --schema-only differs"; head -40 "$WORK/${low}_dumpdiff.txt"; fi
    if diff -q "$WORK/${low}_order_old.txt" "$WORK/${low}_order_new.txt" >/dev/null; then echo "INFO  physical column order identical"; else echo "INFO  physical column order differs (information only, not a failure):"; diff "$WORK/${low}_order_old.txt" "$WORK/${low}_order_new.txt" | head -20; fi
    if [ -n "$EVIDENCE_DIR" ]; then cp "$WORK/${low}_dumpdiff.txt" "$EVIDENCE_DIR/${low}_pgdump_diff.txt"; cp "$WORK/${low}_catdiff.txt" "$EVIDENCE_DIR/${low}_catalog_diff.txt"; fi
    psqlc -c "DROP DATABASE IF EXISTS \"$odb\" WITH (FORCE)" >/dev/null
  fi
  psqlc -c "DROP DATABASE IF EXISTS \"$db\" WITH (FORCE)" >/dev/null
done

echo
if [ "$FAILED" = 0 ]; then echo "ALL CHECKS PASSED"; else echo "SOME CHECKS FAILED"; fi
exit "$FAILED"
