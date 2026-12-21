#!/usr/bin/env bash
# Rebuilds the images of the local Docker stack (deploy/local, profile `apps`)
# that are older than their sources, and recreates those containers.
#
#   bash .claude/skills/local-stack/rebuild.sh            # only outdated images
#   bash .claude/skills/local-stack/rebuild.sh --all      # every image
#   bash .claude/skills/local-stack/rebuild.sh --dry-run  # only list what would be rebuilt
#   bash .claude/skills/local-stack/rebuild.sh identity web   # these services
#   bash .claude/skills/local-stack/rebuild.sh --full-verify web   # web: ignore the Nx cache (every check runs)
#
# An image is outdated when a file it is built from is newer than the image:
# .NET service = its Api csproj with all ProjectReferences (transitively), its
# unit tests, the Dockerfile and root build files; web = frontend/.
# Run from Git Bash (GNU find/date). Exit code != 0 when a build or a check fails.
set -uo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../../.." && pwd)"
STACK="$ROOT/deploy/local"
COMPOSE=(docker compose -f "$STACK/docker-compose.yml" --profile apps)

# shellcheck source=../../../scripts/lib/dotnet-graph.sh
source "$ROOT/scripts/lib/dotnet-graph.sh"

# compose service -> microservices/<Dir>
declare -A DOTNET=(
  [actiontokens]=ActionTokens [identity]=Identity [mailer]=Mailer
  [notification]=Notification [photodrop]=PhotoDrop
  [featureflags]=FeatureFlags [gateway]=Gateway
)
ALL_SERVICES=(actiontokens identity mailer notification photodrop featureflags gateway web)

FORCE=0; DRY=0; FULL_VERIFY=0; ONLY=()
for arg in "$@"; do
  case "$arg" in
    --all) FORCE=1 ;;
    --dry-run) DRY=1 ;;
    --full-verify) FULL_VERIFY=1 ;;
    -h|--help) sed -n '2,14p' "$0"; exit 0 ;;
    *) ONLY+=("$arg") ;;
  esac
done

if ! docker info >/dev/null 2>&1; then
  echo "Docker nie działa: uruchom Docker Desktop." >&2; exit 1
fi

sources_of() {
  local svc="$1"
  if [[ "$svc" == web ]]; then echo "$ROOT/frontend"; return; fi
  local name="${DOTNET[$svc]}"
  local api="$ROOT/microservices/$name/$name.Api"
  project_dirs "$api/$name.Api.csproj" | sort -u
  local tests="$ROOT/microservices-tests/FrTech.$name.Tests.Unit"
  [[ -d "$tests" ]] && echo "$tests"
  echo "$api/Dockerfile"
  local f
  for f in "$ROOT"/Directory.*.props "$ROOT"/global.json "$ROOT"/NuGet.config "$ROOT"/nuget.config; do
    [[ -e "$f" ]] && echo "$f"
  done
}

image_of() {
  [[ "$1" == web ]] && echo "fr-tech/web:local" || echo "fr-tech/$1:local"
}

# Newest source file changed after the image was built (empty = up to date).
changed_after_image() {
  local svc="$1" created epoch
  created="$(docker image inspect -f '{{.Created}}' "$(image_of "$svc")" 2>/dev/null)" || { echo "(brak obrazu)"; return; }
  epoch="$(date -d "$created" +%s)"
  mapfile -t paths < <(sources_of "$svc")
  find "${paths[@]}" \
    \( -name bin -o -name obj -o -name node_modules -o -name dist -o -name .nx -o -name .angular \
       -o -name test-output -o -name test-results -o -name playwright-report -o -name coverage \
       -o -name .claude -o -name .idea -o -name '.git' \) -prune -o \
    -type f -newermt "@$epoch" -print 2>/dev/null | head -1
}

TARGETS=()
CANDIDATES=("${ONLY[@]:-${ALL_SERVICES[@]}}")
for svc in "${CANDIDATES[@]}"; do
  if [[ "$svc" != web && -z "${DOTNET[$svc]:-}" ]]; then
    echo "Nieznany serwis: $svc (znane: ${ALL_SERVICES[*]})" >&2; exit 2
  fi
  if ((FORCE)) || ((${#ONLY[@]})); then
    TARGETS+=("$svc"); echo "  $svc: przebudowa (wymuszona)"; continue
  fi
  newer="$(changed_after_image "$svc")"
  if [[ -n "$newer" ]]; then
    TARGETS+=("$svc"); echo "  $svc: przebudowa (np. ${newer#"$ROOT"/})"
  else
    echo "  $svc: aktualny"
  fi
done

if ((DRY)); then exit 0; fi

# The web image runs `nx format:check --all`: fail fast here, not after minutes of npm ci.
if [[ " ${TARGETS[*]} " == *" web "* ]]; then
  if ! (cd "$ROOT/frontend" && npx nx format:check --all >/dev/null 2>&1); then
    echo "Frontend nie jest sformatowany (obraz web się nie zbuduje). Lista: cd frontend && npx nx format:check --all" >&2
    exit 3
  fi
fi

if ((${#TARGETS[@]})); then
  echo "Buduję i podmieniam: ${TARGETS[*]}"
  # The web image reuses the Nx cache (cache mount); --full-verify runs every check from scratch.
  # The image built here is the one started below (no second build, so no second cache lookup).
  BUILD_TARGETS=("${TARGETS[@]}")
  if ((FULL_VERIFY)) && [[ " ${TARGETS[*]} " == *" web "* ]]; then
    "${COMPOSE[@]}" build --build-arg NX_SKIP_CACHE=1 web || { echo "Budowanie web (full verify) nie powiodło się." >&2; exit 4; }
    BUILD_TARGETS=()
    for svc in "${TARGETS[@]}"; do [[ "$svc" != web ]] && BUILD_TARGETS+=("$svc"); done
    "${COMPOSE[@]}" up -d --no-build web || { echo "Start web nie powiódł się." >&2; exit 4; }
  fi
  if ((${#BUILD_TARGETS[@]})); then
    "${COMPOSE[@]}" up -d --build "${BUILD_TARGETS[@]}" || { echo "Budowanie nie powiodło się." >&2; exit 4; }
  fi
else
  echo "Wszystkie obrazy aktualne."
fi
# Start whatever is stopped (also infra), without rebuilding.
"${COMPOSE[@]}" up -d >/dev/null 2>&1 || true

# Health: wait up to 2 min for containers, then the entry points.
echo "Sprawdzam stos..."
ok=0
for _ in $(seq 1 24); do
  if curl -fsS -o /dev/null http://localhost:8080/healthz \
     && curl -fsS -o /dev/null http://localhost:5080/FeatureFlags/GetFeatureFlags; then ok=1; break; fi
  sleep 5
done
"${COMPOSE[@]}" ps --format 'table {{.Service}}\t{{.Status}}'
bad="$("${COMPOSE[@]}" ps -a --format '{{.Service}} {{.State}}' | grep -vE ' running$' || true)"
errors=0
for svc in "${TARGETS[@]}"; do
  lines="$("${COMPOSE[@]}" logs --since 5m "$svc" 2>/dev/null | grep -E 'fail:|crit:|Unhandled exception|\[emerg\]' | head -5)"
  if [[ -n "$lines" ]]; then errors=1; echo "--- błędy w logach: $svc"; echo "$lines"; fi
done
if ((ok)) && [[ -z "$bad" ]] && ((errors == 0)); then
  echo "OK: aplikacja http://localhost:8080, Gateway http://localhost:5080"
  exit 0
fi
[[ -n "$bad" ]] && echo "Nie działa: $bad" >&2
((ok)) || echo "Brak odpowiedzi z :8080/healthz lub Gateway :5080." >&2
exit 5
