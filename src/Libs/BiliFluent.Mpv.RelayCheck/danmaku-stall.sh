#!/usr/bin/env bash
# Run the isolated console harness, never the application.
set -euo pipefail
script="$(readlink -f "${BASH_SOURCE[0]}")"
root="$(git -C "$(dirname "$script")" rev-parse --show-toplevel)"
base="${DMSTALL_BASE:-/tmp/opencode/dmstall}"
out="$base/runs/$(date -u +%Y%m%dT%H%M%SZ)"
lease="/tmp/opencode/bilifluent-smoke.lock.d"
mkdir -p "$out"
owned=0
cleanup() {
    if [[ -f "$out/runner.pid" ]]; then
        pid="$(<"$out/runner.pid")"
        [[ "$pid" =~ ^[0-9]+$ ]] && taskkill.exe /PID "$pid" /T /F >/dev/null 2>&1 || true
    fi
    if (( owned )); then rm -rf -- "$lease"; fi
}
trap cleanup EXIT
trap 'exit 130' INT TERM
deadline=$((SECONDS + 2400))
while ! mkdir "$lease" 2>/dev/null; do
    if (( SECONDS >= deadline )); then
        printf '# 弹幕停顿测量\n\n40 分钟内未取得独占锁，未测量。\n' > "$out/summary.md"
        exit 1
    fi
    sleep 1
done
owned=1
printf 'dmstall %s\n' "$(date -u +%FT%TZ)" > "$lease/owner"
media="${DMSTALL_MEDIA:-/tmp/opencode/cpucost/media}"
remaining=$((deadline - SECONDS))
args=(-Root "$(wslpath -w "$root")" -Media "$(wslpath -w "$media")" -Out "$(wslpath -w "$out")" -Lease "$(wslpath -w "$lease")" -MaxSeconds "$remaining")
nuget="$root/.nuget-clean"
if [[ ! -d "$nuget" ]]; then nuget="$root/../../BiliFluent/.nuget-clean"; fi
args+=(-NugetPackages "$(wslpath -w "$(readlink -f "$nuget")")")
if [[ -n "${DMSTALL_ASS:-}" ]]; then args+=(-Ass "$(wslpath -w "$DMSTALL_ASS")"); fi
printf 'OUTPUT=%s\n' "$out"
timeout --foreground --signal=TERM --kill-after=10s "${remaining}s" powershell.exe -NoProfile -ExecutionPolicy Bypass \
    -File "$(wslpath -w "$(dirname "$script")/danmaku-stall.ps1")" "${args[@]}" "$@"
