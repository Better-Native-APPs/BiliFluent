#!/usr/bin/env bash
# Standalone, bounded matrix. Session checks happen in the console runner before any lease.
set -euo pipefail
script="$(readlink -f "${BASH_SOURCE[0]}")"
root="$(git -C "$(dirname "$script")" rev-parse --show-toplevel)"
base="${CPU_COST_BASE:-/tmp/opencode/cpucost}"
media="${CPU_COST_MEDIA:-$base/media}"
lease="${CPU_COST_LOCK:-/tmp/opencode/bilifluent-smoke.lock.d}"
out="${CPU_COST_OUT:-$base/core-$(date -u +%Y%m%dT%H%M%SZ)}"
state="${CPU_COST_STATE:-$base/core-status.json}"
check="${CPU_COST_CHECK_DLL:-$base/runner/BiliFluent.Mpv.RelayCheck.dll}"
maximum="${CPU_COST_MAX_SECONDS:-5400}"
extra=()
for argument in "$@"; do
    case "$argument" in
        --dry-run) extra+=(-DryRun) ;;
        --preflight-only) extra+=(-PreflightOnly) ;;
        --inject-empty-failure) extra+=(-InjectEmptyFailure) ;;
        *) printf 'Unknown core-runner argument\n' >&2; exit 2 ;;
    esac
done
mkdir -p "$base"
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "$(wslpath -w "$root/src/Libs/BiliFluent.Mpv.RelayCheck/cpu-cost-core.ps1")" \
    -Root "$(wslpath -w "$root")" -Media "$(wslpath -w "$media")" -Out "$(wslpath -w "$out")" \
    -Lease "$(wslpath -w "$lease")" -State "$(wslpath -w "$state")" -CheckDll "$(wslpath -w "$check")" -MaxSeconds "$maximum" "${extra[@]}"
