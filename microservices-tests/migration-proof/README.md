# Migration proof (Up / Down / Up)

`migration_proof.sh` checks the migrations of the five service contexts (Identity, ActionTokens, PhotoDrop,
Notification, Mailer) on throw-away databases. Until the first deployment each context has exactly one generated
migration, `Initial`. For every context the script checks that:

1. exactly one migration exists and its name ends with `_Initial`;
2. `dotnet ef migrations has-pending-model-changes` exits 0 (the migration matches the model);
3. Up on an empty database works and the catalog listing is saved;
4. Down to `0` leaves no table, sequence, view, function or type (the empty history table may stay);
5. Up again gives an identical catalog listing;
6. with `COMPARE_REF=<git revision>`: the schema built from the migrations of that older revision (taken with
   `git archive`, nothing is checked out in the repo) has an identical catalog listing and an identical normalised
   `pg_dump --schema-only`. The allow-list of differences is empty. The physical column order is printed as
   information only (columns added by `ALTER` sit last in an old database).

The catalog listing covers columns (type, nullability, default, identity, generated, collation), constraints, indexes,
sequences with options, views, functions, triggers, types and extensions; `__EFMigrationsHistory` is excluded. The
script fails on a difference, on a failed command and on an empty listing.

```bash
bash microservices-tests/migration-proof/migration_proof.sh | tee result.txt
COMPARE_REF=<sha> EVIDENCE_DIR=<dir> bash microservices-tests/migration-proof/migration_proof.sh
```

It starts its own `postgres:17` container (no volume, removed at exit). `PG=<container>` uses another one; the local
stack's `fr-tech-local-postgres-1` is refused. The `FrTech*` databases are never touched. Needs docker, the .NET SDK,
`dotnet ef`, node and git.

Warning: `Down` of `Initial` deletes every table of its context. It is a test step, never a rollback.

The older `result-*.txt` files are records of the migrations that existed before the squash; their ids no longer exist.
