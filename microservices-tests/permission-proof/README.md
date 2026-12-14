# Notification permission proof

Repeatable proof of who may see and change which notification (inbox, bell,
mark as read, hide, undo). It runs against the LOCAL stack through the Gateway
and checks the database directly. It needs no secrets: it creates two
throw-away accounts and test rows and removes them at the end.

For a proof tied to one commit, build the two images from a Git archive
in Git Bash at the repository root. Start the existing local stack first.

```bash
set -o pipefail
revision=$(git rev-parse HEAD)
git archive "$revision" | docker build --label "org.opencontainers.image.revision=$revision" \
  -f microservices/Notification/Notification.Api/Dockerfile -t fr-tech/notification:local -
git archive "$revision" | docker build --label "org.opencontainers.image.revision=$revision" \
  -f microservices/Gateway/Gateway.Api/Dockerfile -t fr-tech/gateway:local -
docker compose -f deploy/local/docker-compose.yml --profile apps up -d --no-deps --no-build notification gateway
python -u microservices-tests/permission-proof/notification_permission_proof.py | tee result.txt
```

The output records the UTC run time, branch, commit, tracked and untracked
changes in the notification paths, and the IDs and revisions of the images
running in the two containers. Exit code 0 means every check passed.

`result-*.txt` files are raw outputs of past runs.
