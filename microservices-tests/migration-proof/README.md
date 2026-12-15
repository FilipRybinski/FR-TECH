# Migration proof (Up / Down / Up)

`migration_proof.sh` replays the migrations of the "names removed + e-mail code
sign-in" change on throw-away databases in the local Postgres container, with
rows in them, and checks the data after each step:

- Identity: `RemoveNameUseEmail`, `AddEmailSignInCodes`, `BindSignInCodesToAccessStamp`
  (baseline `AddSignInAlertLimits`);
- Notification: `AuthorEmailInsteadOfName` (baseline `RemoveUserMessages`).

It applies only the SQL that `dotnet ef migrations script` generates from the
migrations, which is what the services run at startup. The `FrTech*` databases
are never touched; the throw-away databases are dropped at the end.

```bash
bash microservices-tests/migration-proof/migration_proof.sh | tee result.txt
```

Needs the local stack (container `fr-tech-local-postgres-1`, override with `PG=`),
the .NET SDK and `dotnet ef`. Data effects it demonstrates:

- Up drops names for good; the audit actor becomes `ActorEmail` (filled from the account, empty when the account is gone).
- Down brings the columns back **empty** (names are not restored) and turns `email-code` sessions into `password` sessions so the old check constraint holds.
- `BindSignInCodesToAccessStamp` deletes pending codes (users request a new one).
- No identity, audit entry, notification or batch is lost in any direction.
