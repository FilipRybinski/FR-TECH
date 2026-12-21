# shellcheck shell=bash
# Shared by .claude/skills/local-stack/rebuild.sh and scripts/test-affected.sh (source it).

# Directories of a csproj and of every project it references, transitively.
project_dirs() {
  local queue=("$1") seen="" csproj dir ref
  while ((${#queue[@]})); do
    csproj="${queue[0]}"; queue=("${queue[@]:1}")
    csproj="$(realpath -m "$csproj")"
    [[ " $seen " == *" $csproj "* ]] && continue
    seen="$seen $csproj"
    dir="$(dirname "$csproj")"
    echo "$dir"
    while IFS= read -r ref; do
      [[ -n "$ref" ]] && queue+=("$dir/${ref//\\//}")
    done < <(grep -oE 'ProjectReference Include="[^"]+"' "$csproj" 2>/dev/null | sed -E 's/.*Include="([^"]+)"/\1/')
  done
}
