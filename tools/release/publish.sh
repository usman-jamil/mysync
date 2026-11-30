#!/bin/sh
# Publishes the mysync binary for one runtime: the one place the release flags live (CLAUDE.md §16).
# The release workflow, the Nx `publish` target, CI's trimmed-binary tests and update-e2e.sh all
# call it, so every binary anyone tests is built the way releases are.
#
#   tools/release/publish.sh <rid> <output folder> [more dotnet publish arguments...]
#
# The binary is trimmed. The trimmer may only warn about the assemblies in ALLOWED below (each
# reported once, IL2104); any other trim warning fails the publish, because it can mean code
# that is removed but still needed at runtime. Run with TRIM_DETAIL=1 to see every warning.

set -eu

[ $# -ge 2 ] || { echo "usage: publish.sh <rid> <output folder> [dotnet publish arguments...]" >&2; exit 2; }
rid="$1"
out="$2"
shift 2

# Scrutor (handler and decorator registration) and FluentValidation (validator registration) scan
# MySync.Application by reflection. That is safe trimmed only because MySync.Cli.csproj keeps that
# assembly whole (TrimmerRootAssembly); nothing else of theirs is reflected over.
ALLOWED="FluentValidation FluentValidation.DependencyInjectionExtensions Scrutor"

root="$(cd "$(dirname "$0")/../.." && pwd)"
log="$(mktemp)"
trap 'rm -f "$log"' EXIT

detail=""
[ "${TRIM_DETAIL:-}" = "1" ] && detail="-p:TrimmerSingleWarn=false"

# IL2104 ("assembly X produced trim warnings") isn't an error here, so the allowlist below decides.
# Every other warning, trim warnings included, is still an error (TreatWarningsAsErrors).
status=0
dotnet publish "$root/apps/mysync/MySync.Cli.csproj" \
  --configuration Release \
  --runtime "$rid" \
  --self-contained true \
  --output "$out" \
  -p:PublishSingleFile=true \
  -p:EnableCompressionInSingleFile=true \
  -p:IncludeNativeLibrariesForSelfExtract=true \
  -p:InvariantGlobalization=true \
  -p:DebugType=embedded \
  -p:PublishTrimmed=true \
  -p:WarningsNotAsErrors=IL2104 \
  $detail \
  "$@" > "$log" 2>&1 || status=$?
cat "$log"
[ "$status" -eq 0 ] || exit "$status"

unexpected=""
for assembly in $(sed -n "s/.*IL2104: Assembly '\([^']*\)' produced trim warnings.*/\1/p" "$log" | sort -u); do
  case " $ALLOWED " in
    *" $assembly "*) ;;
    *) unexpected="$unexpected $assembly" ;;
  esac
done

if [ -n "$unexpected" ]; then
  echo "publish.sh: new trim warnings from:$unexpected" >&2
  echo "  Run with TRIM_DETAIL=1 to see them. If that code is reached by reflection, keep the assembly whole" >&2
  echo "  (TrimmerRootAssembly in apps/mysync/MySync.Cli.csproj) and add it to ALLOWED here, saying why." >&2
  exit 1
fi

echo "publish.sh: $out/$( [ "${rid#win}" != "$rid" ] && echo mysync.exe || echo mysync ) ($rid, trimmed)"
