#!/usr/bin/env bash
# Runs only the unit-test projects touched by the changes (in parallel, one solution filter).
#
#   bash scripts/test-affected.sh                 # since the last green run (refs/fr-tech/last-green-dotnet)
#   bash scripts/test-affected.sh --base <ref>    # since <ref>
#   bash scripts/test-affected.sh --all           # every test project
#   bash scripts/test-affected.sh --dry-run       # only print the selection and why
#
# A test project is touched when a changed file lies in its directory or in the directory of any
# project it references (transitively). Everything runs when FrTech.sln, Directory.*, global.json,
# nuget.config or anything in microservices/Shared changed. Changed = committed since the base,
# staged, unstaged and untracked files. Without a usable base: all projects.
# On success with a clean tree the ref is moved to HEAD (local only, never pushed).
# The full `dotnet test FrTech.sln` stays the gate before production.
set -uo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
# shellcheck source=lib/dotnet-graph.sh
source "$ROOT/scripts/lib/dotnet-graph.sh"
REF=refs/fr-tech/last-green-dotnet

BASE=""; ALL=0; DRY=0
while (($#)); do
  case "$1" in
    --base) BASE="${2:-}"; shift ;;
    --all) ALL=1 ;;
    --dry-run) DRY=1 ;;
    -h|--help) sed -n '2,14p' "$0"; exit 0 ;;
    *) echo "Unknown argument: $1" >&2; exit 2 ;;
  esac
  shift
done

cd "$ROOT"
if ((!ALL)) && [[ -z "$BASE" ]]; then
  if git rev-parse --verify --quiet "$REF" >/dev/null && git merge-base --is-ancestor "$REF" HEAD 2>/dev/null; then
    BASE="$REF"
  else
    echo "No usable $REF: all test projects."; ALL=1
  fi
fi
if [[ -n "$BASE" ]] && ! git rev-parse --verify --quiet "$BASE^{commit}" >/dev/null; then
  echo "Unknown base: $BASE" >&2; exit 2
fi

mapfile -t TESTS < <(ls microservices-tests/FrTech.*.Tests.Unit/*.csproj)
SELECTED=()
declare -A WHY

if ((ALL)); then
  SELECTED=("${TESTS[@]}")
  for t in "${TESTS[@]}"; do WHY[$t]="all projects requested"; done
else
  mapfile -t CHANGED < <({
    git diff --name-only "$BASE" HEAD
    git diff --name-only
    git diff --name-only --cached
    git ls-files --others --exclude-standard
  } | grep -v -E "(^|/)(Dockerfile|\.dockerignore)$|\.md$" | sort -u)
  global=""
  for f in "${CHANGED[@]}"; do
    case "$f" in
      FrTech.sln|Directory.*|global.json|nuget.config|NuGet.config|microservices/Shared/*) global="$f"; break ;;
    esac
  done
  for t in "${TESTS[@]}"; do
    if [[ -n "$global" ]]; then SELECTED+=("$t"); WHY[$t]="$global (affects every project)"; continue; fi
    while IFS= read -r dir; do
      rel="${dir#"$ROOT"/}"
      for f in "${CHANGED[@]}"; do
        if [[ "$f" == "$rel/"* ]]; then SELECTED+=("$t"); WHY[$t]="$f"; break 2; fi
      done
    done < <(project_dirs "$ROOT/$t")
  done
fi

if ((${#SELECTED[@]} == 0)); then
  echo "No test project is affected: nothing to run."
  exit 0
fi
echo "Test projects (${#SELECTED[@]}/${#TESTS[@]}):"
for t in "${SELECTED[@]}"; do echo "  $(basename "$(dirname "$t")"): ${WHY[$t]}"; done
((DRY)) && exit 0

mkdir -p obj
{
  echo '{'
  echo '  "solution": {'
  echo '    "path": "..\\FrTech.sln",'
  echo '    "projects": ['
  last=$((${#SELECTED[@]} - 1))
  for i in "${!SELECTED[@]}"; do
    p="${SELECTED[$i]//\//\\\\}"
    ((i == last)) && echo "      \"$p\"" || echo "      \"$p\","
  done
  echo '    ]'
  echo '  }'
  echo '}'
} > obj/affected-tests.slnf

if dotnet test obj/affected-tests.slnf -c Release; then
  if [[ -z "$(git status --porcelain)" ]]; then
    git update-ref "$REF" HEAD && echo "last-green-dotnet updated: $(git rev-parse --short HEAD)"
  else
    echo "last-green-dotnet not updated: the working tree is not clean."
  fi
else
  exit 1
fi
