# Notification permission proof

Repeatable proof of who may see and change which notification (inbox, bell,
mark as read, hide, undo). It runs against the LOCAL stack through the Gateway
and checks the database directly. It needs no secrets: it creates two
throw-away accounts and test rows and removes them at the end.

```bash
bash .claude/skills/local-stack/rebuild.sh notification web   # once, if the stack is old
python microservices-tests/permission-proof/notification_permission_proof.py | tee result.txt
```

The first lines of the output record the tree state (HEAD, branch, number of
dirty entries, sha256 of the diff against HEAD for the notification paths), so
a stored result can be matched to the code it was produced from. Exit code 0 =
all checks passed.

`result-*.txt` files are raw outputs of past runs.
