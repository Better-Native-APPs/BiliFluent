#!/usr/bin/env bash
# Generate repeatable, moving DASH-like video/audio fixtures without installing ffmpeg.
set -euo pipefail
output="${1:?usage: cpu-cost-media.sh output-directory smoke-lock-directory}"
lease="${2:?smoke-lock-directory is required}"
mkdir -p "$output"
owned=0
release() {
    if [[ "$owned" == 1 ]]; then
        rm -f "$lease/owner"
        rmdir "$lease"
        owned=0
    fi
}
trap release EXIT
acquire() {
    until mkdir "$lease" 2>/dev/null; do sleep 5; done
    owned=1
    printf 'cpucost media-%s %s\n' "$1" "$(date -u +%FT%TZ)" > "$lease/owner"
}
ffmpeg() { nix shell --offline nixpkgs#ffmpeg -c ffmpeg -hide_banner -nostdin -loglevel warning "$@"; }
ffprobe() { nix shell --offline nixpkgs#ffmpeg -c ffprobe -v error "$@"; }

if [[ ! -f "$output/audio.m4a" ]]; then
    acquire audio
    ffmpeg -f lavfi -i 'sine=frequency=440:sample_rate=48000:duration=120' \
        -ac 2 -c:a aac -b:a 128k -map_metadata -1 \
        -movflags +frag_keyframe+empty_moov+default_base_moof -y "$output/audio.m4a"
    ffprobe -show_streams -show_format -of json "$output/audio.m4a" > "$output/audio.probe.json"
    release
    sleep 30
fi

# A 12-second moving/noisy segment is repeated ten times by lossless remuxing.
# Each final file is 120 seconds, with a two-second keyframe/fragment interval.
for spec in 'A 1920 1080 30 3000 h264' 'B 1920 1080 60 6000 h264' \
    'C 3840 2160 30 15000 h264' 'D 3840 2160 60 25000 h264' \
    'E 3840 2160 60 15000 hevc' 'B-high 1920 1080 60 25000 h264' \
    'D-low 3840 2160 60 6000 h264' 'E120 3840 2160 120 45000 hevc'; do
    read -r name width height fps kbps codec <<< "$spec"
    if [[ -f "$output/$name.m4s" && -f "$output/$name.probe.json" ]]; then continue; fi
    acquire "$name"
    filter="testsrc2=size=${width}x${height}:rate=${fps}:duration=12,noise=alls=3:allf=t:all_seed=347"
    common=(-f lavfi -i "$filter" -an -pix_fmt yuv420p -threads 8 -g "$((fps * 2))" \
        -b:v "${kbps}k" -maxrate "${kbps}k" -bufsize "$((kbps * 2))k" -map_metadata -1)
    if [[ "$codec" == h264 ]]; then
        ffmpeg "${common[@]}" -c:v libx264 -preset veryfast -profile:v high \
            -x264-params "nal-hrd=cbr:force-cfr=1:scenecut=0:keyint=$((fps * 2)):min-keyint=$((fps * 2))" \
            -movflags +faststart -y "$output/$name.segment.mp4"
    else
        ffmpeg "${common[@]}" -c:v libx265 -preset ultrafast -tag:v hvc1 \
            -x265-params "pools=8:frame-threads=3:hrd=1:strict-cbr=1:vbv-maxrate=${kbps}:vbv-bufsize=$((kbps * 2)):scenecut=0:keyint=$((fps * 2)):min-keyint=$((fps * 2)):log-level=error" \
            -movflags +faststart -y "$output/$name.segment.mp4"
    fi
    ffmpeg -stream_loop 9 -i "$output/$name.segment.mp4" -t 120 -an -c:v copy \
        -map_metadata -1 -movflags +frag_keyframe+empty_moov+default_base_moof -f mp4 -y "$output/$name.m4s"
    ffprobe -show_streams -show_format -of json "$output/$name.m4s" > "$output/$name.probe.json"
    printf 'MEDIA_READY sample=%s bytes=%s utc=%s\n' "$name" "$(stat -c %s "$output/$name.m4s")" "$(date -u +%FT%TZ)"
    release
    sleep 30
done
