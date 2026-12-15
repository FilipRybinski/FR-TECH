#!/usr/bin/env bash
# Reproducible Up / Down / Up record of the migrations of the "names removed + e-mail code sign-in" change
# (Identity: RemoveNameUseEmail through IssueSignUpSecretsOnRequest; Notification: AuthorEmailInsteadOfName).
#
# For each service it creates a THROW-AWAY database in the local Postgres container, builds the schema of the last
# migration before the change with `dotnet ef migrations script`, inserts a few rows, applies the Up script, checks the
# data, applies the Down script, checks again, applies Up once more, and drops the database. Only the SQL generated from
# the migrations is applied: that is exactly what the service runs at startup.
#
#   bash microservices-tests/migration-proof/migration_proof.sh | tee result.txt
#
# Needs: the local stack (container fr-tech-local-postgres-1; override with PG=...), dotnet SDK and `dotnet ef`.
# It never touches the FrTech* databases.
set -uo pipefail

# These credentials only construct the EF design-time host; no service uses them at runtime.
export ASPNETCORE_ENVIRONMENT=Development
export SignInCodeIssuerAuthorizationConfiguration__SigningKey
SignInCodeIssuerAuthorizationConfiguration__SigningKey="$(node -p "require('node:crypto').randomBytes(32).toString('base64')")" || exit 1

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
PG="${PG:-fr-tech-local-postgres-1}"
WORK="$(mktemp -d)"
SUFFIX="$(date +%s)"
FAILED=0
CURRENT_DB=""

cleanup() {
  [ -n "$CURRENT_DB" ] && docker exec "$PG" psql -U postgres -X -q -c "DROP DATABASE IF EXISTS \"$CURRENT_DB\" WITH (FORCE)" >/dev/null 2>&1
  rm -rf "$WORK"
}
trap cleanup EXIT

sql_file() { docker exec -i "$PG" psql -U postgres -d "$CURRENT_DB" -X -q -v ON_ERROR_STOP=1 >/dev/null 2>"$WORK/err.txt" < "$1"; }
sql() { docker exec "$PG" psql -U postgres -d "$CURRENT_DB" -X -q -At -v ON_ERROR_STOP=1 -c "$1"; }

apply() { # file, what
  if sql_file "$1"; then echo "PASS  applied: $2"; else echo "FAIL  applied: $2"; cat "$WORK/err.txt"; FAILED=1; fi
}
expect() { # description, expected, sql
  local got; got="$(sql "$3" 2>&1 | tr '\n' ' ' | sed 's/ $//')"
  if [ "$got" = "$2" ]; then echo "PASS  $1  [$got]"; else echo "FAIL  $1  [expected '$2', got '$got']"; FAILED=1; fi
}
has_col() { sql "SELECT count(*) FROM information_schema.columns WHERE table_schema='public' AND table_name='$1' AND column_name='$2'"; }
expect_col() { expect "$1" "$2" "SELECT count(*) FROM information_schema.columns WHERE table_schema='public' AND table_name='$3' AND column_name='$4'"; }

gen() { # service dir, context, from, to, out
  local svc="$1" ctx="$2"
  ( cd "$ROOT/microservices" && dotnet ef migrations script "$3" "$4" -p "$svc/$svc.Infrastructure" -s "$svc/$svc.Api" \
      --context "$ctx" -o "$WORK/$5" --no-build >/dev/null 2>"$WORK/ef.txt" ) || { echo "FAIL  generate $5"; cat "$WORK/ef.txt"; FAILED=1; return 1; }
  sed -i '1s/^\xEF\xBB\xBF//' "$WORK/$5"
}

new_db() {
  CURRENT_DB="migproof_${1}_${SUFFIX}"
  docker exec "$PG" psql -U postgres -X -q -c "CREATE DATABASE \"$CURRENT_DB\"" >/dev/null
}
drop_db() {
  docker exec "$PG" psql -U postgres -X -q -c "DROP DATABASE IF EXISTS \"$CURRENT_DB\" WITH (FORCE)" >/dev/null
  CURRENT_DB=""
}

echo "== migration proof $(date -u +%FT%TZ)  commit: $(git -C "$ROOT" rev-parse --short HEAD)  dirty: $(git -C "$ROOT" status --porcelain -- microservices | wc -l) files"
echo "building the two API projects (incremental)..."
( cd "$ROOT/microservices" && dotnet build Identity/Identity.Api -nologo -v q >/dev/null && dotnet build Notification/Notification.Api -nologo -v q >/dev/null ) \
  || { echo "FAIL  build"; exit 1; }

########################################################################################################################
echo
echo "---- Identity: AddSignInAlertLimits (baseline) -> RemoveNameUseEmail -> AddEmailSignInCodes -> BindSignInCodesToAccessStamp -> AuthorizeSignInCodeRequests -> ReserveSignInAttempts -> AddSignUpTickets -> IssueSignUpSecretsOnRequest"
ID_BASE=20261214160616_AddSignInAlertLimits
ID_M1=20261215090504_RemoveNameUseEmail
ID_M2=20261215091752_AddEmailSignInCodes
ID_M3=20261215102935_BindSignInCodesToAccessStamp
ID_M4=20261215124508_AuthorizeSignInCodeRequests
ID_M5=20261215155232_ReserveSignInAttempts
ID_M6=20261215185747_AddSignUpTickets
ID_M7=20261215191508_IssueSignUpSecretsOnRequest
gen Identity IdentityDbContext 0 $ID_BASE id_base.sql &&
gen Identity IdentityDbContext $ID_BASE $ID_M2 id_up12.sql &&
gen Identity IdentityDbContext $ID_M2 $ID_M3 id_up3.sql &&
gen Identity IdentityDbContext $ID_M3 $ID_M4 id_up4.sql &&
gen Identity IdentityDbContext $ID_M4 $ID_M5 id_up5.sql &&
gen Identity IdentityDbContext $ID_M5 $ID_M6 id_up6.sql &&
gen Identity IdentityDbContext $ID_M6 $ID_M7 id_up7.sql &&
gen Identity IdentityDbContext $ID_BASE $ID_M7 id_up.sql &&
gen Identity IdentityDbContext $ID_M7 $ID_BASE id_down.sql || exit 1
echo "scripts: base $(wc -l < "$WORK/id_base.sql") lines, up $(wc -l < "$WORK/id_up.sql"), down $(wc -l < "$WORK/id_down.sql")"

new_db identity
apply "$WORK/id_base.sql" "schema at $ID_BASE"
cat > "$WORK/id_seed.sql" <<'SQL'
INSERT INTO "Roles" ("Id","Name") VALUES ('00000000-0000-0000-0000-0000000000a1','User');
INSERT INTO "Identities" ("Id","Email","Password","Name","Surname","RoleId","CreatedAt")
VALUES ('00000000-0000-0000-0000-0000000000b1','actor@example.test','x','Jan','Kowalski','00000000-0000-0000-0000-0000000000a1',now()),
       ('00000000-0000-0000-0000-0000000000b2','target@example.test','x','Anna','Nowak','00000000-0000-0000-0000-0000000000a1',now());
INSERT INTO "AdminAuditEntries" ("Id","TargetUserId","ActorId","ActorName","Action","At")
VALUES ('00000000-0000-0000-0000-0000000000c1','00000000-0000-0000-0000-0000000000b2','00000000-0000-0000-0000-0000000000b1','Jan Kowalski','Block',now()),
       ('00000000-0000-0000-0000-0000000000c2','00000000-0000-0000-0000-0000000000b2','00000000-0000-0000-0000-0000000000ff','Gone Admin','Unblock',now()),
       ('00000000-0000-0000-0000-0000000000c3','00000000-0000-0000-0000-0000000000b2',NULL,NULL,'Block',now());
INSERT INTO "UserSessions" ("Id","UserId","Method","Browser","Os","Device","CreatedAt","LastSeenAt","EndsAt")
VALUES ('00000000-0000-0000-0000-0000000000d1','00000000-0000-0000-0000-0000000000b1','password','Chrome','Windows','desktop',now(),now(),now()+interval '1 day'),
       ('00000000-0000-0000-0000-0000000000d2','00000000-0000-0000-0000-0000000000b1','google','Chrome','Windows','desktop',now(),now(),now()+interval '1 day');
SQL
apply "$WORK/id_seed.sql" "seed: 2 identities with names, 3 audit entries (known actor, vanished actor, no actor), 2 sessions"
expect "baseline: names present" "Jan Kowalski" "SELECT \"Name\"||' '||\"Surname\" FROM \"Identities\" WHERE \"Email\"='actor@example.test'"

echo "-- Up (RemoveNameUseEmail, AddEmailSignInCodes)"
apply "$WORK/id_up12.sql" "Up to $ID_M2"
expect_col "Identities.Name is gone" 0 Identities Name
expect_col "Identities.Surname is gone" 0 Identities Surname
expect_col "AdminAuditEntries.ActorName is gone" 0 AdminAuditEntries ActorName
expect_col "AdminAuditEntries.ActorEmail exists" 1 AdminAuditEntries ActorEmail
expect "audit actor e-mail is filled from the account" "actor@example.test" "SELECT \"ActorEmail\" FROM \"AdminAuditEntries\" WHERE \"Id\"='00000000-0000-0000-0000-0000000000c1'"
expect "audit entry of a vanished actor has no e-mail" "" "SELECT coalesce(\"ActorEmail\",'') FROM \"AdminAuditEntries\" WHERE \"Id\"='00000000-0000-0000-0000-0000000000c2'"
expect "no audit entry lost" 3 'SELECT count(*) FROM "AdminAuditEntries"'
expect "no identity lost" 2 'SELECT count(*) FROM "Identities"'
expect "SignInCodes table exists and is empty" 0 'SELECT count(*) FROM "SignInCodes"'

# a code row written by the previous version of the code (no access stamp yet)
sql "INSERT INTO \"SignInCodes\" (\"UserId\",\"RequestId\",\"CodeHash\",\"KeyProtected\",\"CreatedAt\",\"ExpiresAt\",\"Attempts\",\"IssuedCount\",\"IssueWindowStartedAt\")
     VALUES ('00000000-0000-0000-0000-0000000000b1','00000000-0000-0000-0000-0000000000e1','\x00','k',now(),now()+interval '10 minutes',0,1,now())" >/dev/null
expect "a code row exists before the last migration" 1 'SELECT count(*) FROM "SignInCodes"'
expect "session method email-code is allowed" 1 "WITH i AS (INSERT INTO \"UserSessions\" (\"Id\",\"UserId\",\"Method\",\"Browser\",\"Os\",\"Device\",\"CreatedAt\",\"LastSeenAt\",\"EndsAt\") VALUES ('00000000-0000-0000-0000-0000000000d3','00000000-0000-0000-0000-0000000000b1','email-code','Chrome','Windows','desktop',now(),now(),now()+interval '1 day') RETURNING 1) SELECT count(*) FROM i"

echo "-- Up (BindSignInCodesToAccessStamp)"
apply "$WORK/id_up3.sql" "Up to $ID_M3"
expect "old code rows are deleted (they were not bound to an access stamp)" 0 'SELECT count(*) FROM "SignInCodes"'
expect_col "SignInCodes.AccessStamp exists" 1 SignInCodes AccessStamp
expect_col "SignInCodes.DailyCount exists" 1 SignInCodes DailyCount
expect_col "SignInCodes.DailyWindowStartedAt exists" 1 SignInCodes DailyWindowStartedAt
expect "latest migration recorded" "$ID_M3" 'SELECT "MigrationId" FROM "__EFMigrationsHistory" ORDER BY "MigrationId" DESC LIMIT 1'

echo "-- Up (AuthorizeSignInCodeRequests)"
apply "$WORK/id_up4.sql" "Up to $ID_M4"
expect "request table exists and is empty" 0 'SELECT count(*) FROM "SignInCodeRequests"'
expect_col "request claim records IssuedAt" 1 SignInCodeRequests IssuedAt
sql "INSERT INTO \"SignInCodeRequests\" (\"Id\",\"Email\",\"ExpiresAt\") VALUES (gen_random_uuid(),'fixture@example.test',now()+interval '10 minutes')" >/dev/null
expect "a pending request can be stored" 1 'SELECT count(*) FROM "SignInCodeRequests" WHERE "IssuedAt" IS NULL'

# an attempts row written before the reservation migration: three failures and a lockout deadline
sql "INSERT INTO \"SignInAttempts\" (\"Key\",\"FailedCount\",\"WindowStartedAt\",\"LockedUntil\")
     VALUES ('pw|old@example.test',3,now(),now()+interval '10 minutes'),('pw|clean@example.test',0,now(),NULL)" >/dev/null
sql "UPDATE \"SignInCodeRequests\" SET \"IssuedAt\"=now() WHERE \"Email\"='fixture@example.test'" >/dev/null

echo "-- Up (ReserveSignInAttempts)"
apply "$WORK/id_up5.sql" "Up to $ID_M5"
expect_col "SignInAttempts.Reservations exists" 1 SignInAttempts Reservations
expect_col "SignInAttempts.LockReservation exists" 1 SignInAttempts LockReservation
expect "old failures became three unreturnable reservations" "{0,0,0}" "SELECT \"Reservations\" FROM \"SignInAttempts\" WHERE \"Key\"='pw|old@example.test'"
expect "a row without failures has no reservations" "{}" "SELECT \"Reservations\" FROM \"SignInAttempts\" WHERE \"Key\"='pw|clean@example.test'"
expect "the lockout deadline of the old row is kept" 1 "SELECT count(*) FROM \"SignInAttempts\" WHERE \"Key\"='pw|old@example.test' AND \"LockedUntil\" > now()"
expect "the reservation sequence issues numbers" 1 "SELECT nextval('\"SignInReservationNumbers\"')"

echo "-- Up (AddSignUpTickets)"
apply "$WORK/id_up6.sql" "Up to $ID_M6"
expect_col "SignUpTickets table exists" 1 SignUpTickets Email
expect_col "SignUpCounters table exists" 1 SignUpCounters Key
expect_col "SignInCodeRequests.Admitted exists" 1 SignInCodeRequests Admitted
expect_col "SignInCodeRequests.ForSignUp exists" 1 SignInCodeRequests ForSignUp
expect_col "SignInCodeRequests.Language exists" 1 SignInCodeRequests Language
expect "the pending request made earlier survived and is not admitted" "false false" "SELECT \"Admitted\" || ' ' || \"ForSignUp\" FROM \"SignInCodeRequests\" WHERE \"Email\"='fixture@example.test'"
expect "no ticket yet" 0 'SELECT count(*) FROM "SignUpTickets"'
sql "INSERT INTO \"SignUpTickets\" (\"Email\",\"RequestId\",\"Method\",\"Language\",\"CodeHash\",\"Attempts\",\"CreatedAt\",\"ExpiresAt\")
     VALUES ('ticket@example.test',gen_random_uuid(),'Code','pl','\x01',0,now(),now()+interval '10 minutes')" >/dev/null
expect "a code ticket made with the first version of the constraint is stored" 1 'SELECT count(*) FROM "SignUpTickets"'

echo "-- Up (IssueSignUpSecretsOnRequest)"
apply "$WORK/id_up7.sql" "Up to $ID_M7"
expect_col "SignUpTickets.KeyProtected exists" 1 SignUpTickets KeyProtected
expect "tickets made before the key column are deleted" 0 'SELECT count(*) FROM "SignUpTickets"'
expect "the material check exists" 1 "SELECT count(*) FROM pg_constraint WHERE conname='CK_SignUpTickets_Method_Material' AND pg_get_constraintdef(oid) LIKE '%KeyProtected%'"
expect "a code ticket with hash and key is accepted" 1 "WITH i AS (INSERT INTO \"SignUpTickets\" (\"Email\",\"RequestId\",\"Method\",\"Language\",\"CodeHash\",\"KeyProtected\",\"Attempts\",\"CreatedAt\",\"ExpiresAt\") VALUES ('a@example.test',gen_random_uuid(),'Code','pl','\x01','k',0,now(),now()+interval '10 minutes') RETURNING 1) SELECT count(*) FROM i"
expect "a link ticket with a secret hash and no key is accepted" 1 "WITH i AS (INSERT INTO \"SignUpTickets\" (\"Email\",\"RequestId\",\"Method\",\"Language\",\"SecretHash\",\"Attempts\",\"CreatedAt\",\"ExpiresAt\") VALUES ('b@example.test',gen_random_uuid(),'Link','pl','\x02',0,now(),now()+interval '10 minutes') RETURNING 1) SELECT count(*) FROM i"
expect "a code ticket without its key is refused by the check" "refused" "SET client_min_messages=warning; DO \$\$ BEGIN INSERT INTO \"SignUpTickets\" (\"Email\",\"RequestId\",\"Method\",\"Language\",\"CodeHash\",\"Attempts\",\"CreatedAt\",\"ExpiresAt\") VALUES ('c@example.test',gen_random_uuid(),'Code','pl','\x01',0,now(),now()+interval '10 minutes'); EXCEPTION WHEN check_violation THEN RAISE NOTICE 'x'; END \$\$; SELECT 'refused' WHERE NOT EXISTS (SELECT 1 FROM \"SignUpTickets\" WHERE \"Email\"='c@example.test')"
expect "latest migration recorded" "$ID_M7" 'SELECT "MigrationId" FROM "__EFMigrationsHistory" ORDER BY "MigrationId" DESC LIMIT 1'

echo "-- Down to $ID_BASE"
apply "$WORK/id_down.sql" "Down to $ID_BASE"
expect "history is back at the baseline" "$ID_BASE" 'SELECT "MigrationId" FROM "__EFMigrationsHistory" ORDER BY "MigrationId" DESC LIMIT 1'
expect_col "SignInCodes table is gone" 0 SignInCodes UserId
expect_col "SignInCodeRequests table is gone" 0 SignInCodeRequests Id
expect_col "SignUpTickets table is gone" 0 SignUpTickets Email
expect_col "SignUpCounters table is gone" 0 SignUpCounters Key
expect_col "SignInAttempts.Reservations is gone" 0 SignInAttempts Reservations
expect_col "SignInAttempts.LockReservation is gone" 0 SignInAttempts LockReservation
expect "the reservation sequence is gone" 0 "SELECT count(*) FROM pg_sequences WHERE sequencename='SignInReservationNumbers'"
expect "the old attempts row and its lockout survive the Down" "3 true" "SELECT \"FailedCount\" || ' ' || (\"LockedUntil\" > now()) FROM \"SignInAttempts\" WHERE \"Key\"='pw|old@example.test'"
expect_col "Identities.Name is back" 1 Identities Name
expect_col "Identities.Surname is back" 1 Identities Surname
expect_col "AdminAuditEntries.ActorName is back" 1 AdminAuditEntries ActorName
expect_col "AdminAuditEntries.ActorEmail is gone" 0 AdminAuditEntries ActorEmail
expect "names are NOT restored (empty by design)" "|" "SELECT string_agg(DISTINCT \"Name\"||'|'||\"Surname\", ',') FROM \"Identities\""
expect "no identity lost" 2 'SELECT count(*) FROM "Identities"'
expect "no audit entry lost" 3 'SELECT count(*) FROM "AdminAuditEntries"'
expect "the e-mail-code session was turned into a password session" "0 3" "SELECT count(*) FILTER (WHERE \"Method\"='email-code') || ' ' || count(*) FROM \"UserSessions\""
expect "the old session check (password, google) is back" "1" "SELECT count(*) FROM pg_constraint WHERE conname='CK_UserSessions_Method' AND pg_get_constraintdef(oid) NOT LIKE '%email-code%'"

echo "-- Up again"
apply "$WORK/id_up.sql" "Up to $ID_M7 again"
expect "latest migration recorded" "$ID_M7" 'SELECT "MigrationId" FROM "__EFMigrationsHistory" ORDER BY "MigrationId" DESC LIMIT 1'
expect "audit actor e-mail is filled again" "actor@example.test" "SELECT \"ActorEmail\" FROM \"AdminAuditEntries\" WHERE \"Id\"='00000000-0000-0000-0000-0000000000c1'"
expect "SignInCodes table exists again" 0 'SELECT count(*) FROM "SignInCodes"'
expect "SignInCodeRequests table exists again" 0 'SELECT count(*) FROM "SignInCodeRequests"'
expect "SignUpTickets and SignUpCounters exist again and are empty" "0 0" 'SELECT (SELECT count(*) FROM "SignUpTickets") || '"' '"' || (SELECT count(*) FROM "SignUpCounters")'
expect_col "SignUpTickets.KeyProtected exists again" 1 SignUpTickets KeyProtected
expect "the old attempts row has three unreturnable reservations again" "{0,0,0}" "SELECT \"Reservations\" FROM \"SignInAttempts\" WHERE \"Key\"='pw|old@example.test'"
drop_db

########################################################################################################################
echo
echo "---- Notification: RemoveUserMessages (baseline) -> AuthorEmailInsteadOfName"
NT_BASE=20261206213323_RemoveUserMessages
NT_M1=20261215090416_AuthorEmailInsteadOfName
gen Notification NotificationDbContext 0 $NT_BASE nt_base.sql &&
gen Notification NotificationDbContext $NT_BASE $NT_M1 nt_up.sql &&
gen Notification NotificationDbContext $NT_M1 $NT_BASE nt_down.sql || exit 1
echo "scripts: base $(wc -l < "$WORK/nt_base.sql") lines, up $(wc -l < "$WORK/nt_up.sql"), down $(wc -l < "$WORK/nt_down.sql")"

new_db notification
apply "$WORK/nt_base.sql" "schema at $NT_BASE"
cat > "$WORK/nt_seed.sql" <<'SQL'
INSERT INTO "NotificationBatches" ("Id","Title","CreatedAt","CreatedById","CreatedByName","Total","Sent","Failed","Emailed")
VALUES ('00000000-0000-0000-0000-0000000000a1','Maintenance',now(),'00000000-0000-0000-0000-0000000000b1','Jan Kowalski',2,2,0,1);
INSERT INTO "Notifications" ("Id","Type","Audience","Title","Text","CreatedAt","AuthorName","BatchId")
VALUES ('00000000-0000-0000-0000-0000000000c1','Admin','Everyone','Maintenance','Short break tonight',now(),'Jan Kowalski','00000000-0000-0000-0000-0000000000a1'),
       ('00000000-0000-0000-0000-0000000000c2','System','Everyone','Welcome','Hello',now(),NULL,NULL);
SQL
apply "$WORK/nt_seed.sql" "seed: 1 batch and 2 notifications, one with an author name"

echo "-- Up"
apply "$WORK/nt_up.sql" "Up to $NT_M1"
expect_col "Notifications.AuthorName is gone" 0 Notifications AuthorName
expect_col "NotificationBatches.CreatedByName is gone" 0 NotificationBatches CreatedByName
expect_col "Notifications.AuthorEmail exists" 1 Notifications AuthorEmail
expect_col "NotificationBatches.CreatedByEmail exists" 1 NotificationBatches CreatedByEmail
expect "old rows show no author (no e-mails to put in place of names)" "0" 'SELECT count(*) FROM "Notifications" WHERE "AuthorEmail" IS NOT NULL'
expect "no notification lost" 2 'SELECT count(*) FROM "Notifications"'
expect "no batch lost" 1 'SELECT count(*) FROM "NotificationBatches"'
sql "UPDATE \"Notifications\" SET \"AuthorEmail\"='admin@example.test' WHERE \"Id\"='00000000-0000-0000-0000-0000000000c1'" >/dev/null

echo "-- Down"
apply "$WORK/nt_down.sql" "Down to $NT_BASE"
expect "history is back at the baseline" "$NT_BASE" 'SELECT "MigrationId" FROM "__EFMigrationsHistory" ORDER BY "MigrationId" DESC LIMIT 1'
expect_col "Notifications.AuthorName is back" 1 Notifications AuthorName
expect_col "NotificationBatches.CreatedByName is back" 1 NotificationBatches CreatedByName
expect_col "Notifications.AuthorEmail is gone" 0 Notifications AuthorEmail
expect_col "NotificationBatches.CreatedByEmail is gone" 0 NotificationBatches CreatedByEmail
expect "names are NOT restored (null by design)" "0" 'SELECT count(*) FROM "Notifications" WHERE "AuthorName" IS NOT NULL'
expect "no notification lost" 2 'SELECT count(*) FROM "Notifications"'

echo "-- Up again"
apply "$WORK/nt_up.sql" "Up to $NT_M1 again"
expect "latest migration recorded" "$NT_M1" 'SELECT "MigrationId" FROM "__EFMigrationsHistory" ORDER BY "MigrationId" DESC LIMIT 1'
expect "no notification lost" 2 'SELECT count(*) FROM "Notifications"'
drop_db

echo
if [ "$FAILED" = 0 ]; then echo "ALL CHECKS PASSED"; else echo "SOME CHECKS FAILED"; fi
exit "$FAILED"
