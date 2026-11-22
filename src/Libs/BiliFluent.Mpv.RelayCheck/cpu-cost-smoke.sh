#!/usr/bin/env bash
# One exclusive pass (or Debug build/check); callers batch passes and yield at least 30 seconds.
set -euo pipefail
mode="${1:?usage: cpu-cost-smoke.sh build|all|measure media-directory data-directory smoke-lock-directory [sample] [variant] [pass]}"
media="${2:?media-directory is required}"
output="${3:?data-directory is required}"
lease="${4:?smoke-lock-directory is required}"
sample="${5:-A}"
variant="${6:-baseline}"
pass="${7:-1}"
root="$(git -C "$(dirname "$0")" rev-parse --show-toplevel)"
script="$root/src/Libs/BiliFluent.Mpv.RelayCheck/cpu-cost-smoke.ps1"
mkdir -p "$output"
key="$sample-$variant-p$pass"
if [[ "$mode" == build || "$mode" == all ]]; then key="$mode"; fi
until mkdir "$lease" 2>/dev/null; do sleep 5; done
release() { rm -f "$lease/owner"; rmdir "$lease"; }
trap release EXIT
printf 'cpucost %s %s\n' "$key" "$(date -u +%FT%TZ)" > "$lease/owner"
psmode="$mode"
if [[ "$mode" == measure ]]; then psmode=cpu-cost-smoke; fi
# The shared NuGet cache is supplied by the caller, never embedded in a tracked file.
export NUGET_PACKAGES="${NUGET_PACKAGES:?set NUGET_PACKAGES to the Windows shared cache path}"
export WSLENV="${WSLENV:+$WSLENV:}NUGET_PACKAGES"
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "$(wslpath -w "$script")" \
    -Root "$(wslpath -w "$root")" -Mode "$psmode" -Media "$(wslpath -w "$media")" \
    -Out "$(wslpath -w "$output")" -Lease "$(wslpath -w "$lease")" -Sample "$sample" -Variant "$variant" -Pass "$pass"
