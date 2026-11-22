#!/usr/bin/env bash
# Three alternating baseline/treatment pairs, with a fair-use pause after the six-pass batch.
# The existing single-pass launcher owns and releases the smoke lease for each arm.
set -euo pipefail
media="${1:?usage: cpu-cost-compare.sh media-directory data-directory smoke-lock-directory sample treatment first-baseline-pass [first-treatment-pass]}"
output="${2:?data-directory is required}"
lease="${3:?smoke-lock-directory is required}"
sample="${4:?sample is required}"
treatment="${5:?treatment is required}"
baseline_start="${6:?first-baseline-pass is required}"
treatment_start="${7:-1}"
script="$(dirname "$0")/cpu-cost-smoke.sh"
manifest="$output/comparison-$sample-$treatment.csv"
if [[ -e "$manifest" ]]; then
    printf 'Comparison already has a manifest; preserve the original data and choose a new data directory.\n' >&2
    exit 1
fi
mkdir -p "$output"
printf 'Comparison,Repetition,Arm,Key\n' > "$manifest"
for index in 0 1 2; do
    repetition="$((index + 1))"
    for arm in baseline treatment; do
        if [[ "$arm" == baseline ]]; then
            variant=baseline
            pass="$((baseline_start + index))"
        else
            variant="$treatment"
            pass="$((treatment_start + index))"
        fi
        key="$sample-$variant-p$pass"
        bash "$script" measure "$media" "$output" "$lease" "$sample" "$variant" "$pass" 2>&1 | tee "$output/$key.log"
        printf '%s,%s,%s,%s\n' "$sample-$treatment" "$repetition" "$arm" "$key" >> "$manifest"
    done
done
# Each individual arm releases the lease; this additional pause guarantees a gap between batches.
sleep 30
