#!/usr/bin/env bash
# 把 disk.webm（或其他片子）抽成绿幕循环帧，放到 assets/accretion-disk/loop/。
set -euo pipefail

root="$(cd "$(dirname "$0")/.." && pwd)"
input="${1:-$root/assets/accretion-disk/disk.webm}"
outdir="${2:-$root/assets/accretion-disk/loop}"

if [[ ! -f "$input" ]]; then
  echo "找不到片子：$input" >&2
  exit 1
fi

if ! command -v ffmpeg >/dev/null 2>&1; then
  echo "需要 ffmpeg 才能抽帧。" >&2
  exit 1
fi

mkdir -p "$outdir"
rm -f "$outdir"/*.png "$outdir"/*.webp

# 最长边不超过 1024，保持绿幕，不要自动去色键。
ffmpeg -y -i "$input" -vf "scale='min(1024,iw)':'min(1024,ih)':force_original_aspect_ratio=decrease" "$outdir/%04d.png"

fps="30"
if command -v ffprobe >/dev/null 2>&1; then
  probed="$(ffprobe -v error -select_streams v:0 -show_entries stream=r_frame_rate -of csv=p=0 "$input" || true)"
  if [[ "$probed" == */* ]]; then
    num="${probed%/*}"
    den="${probed#*/}"
    if [[ "$den" != "0" && -n "$num" && -n "$den" ]]; then
      fps="$(awk -v n="$num" -v d="$den" 'BEGIN { printf "%.4g", n / d }')"
    fi
  elif [[ -n "$probed" ]]; then
    fps="$probed"
  fi
fi

printf '%s\n' "$fps" > "$(dirname "$outdir")/loop.fps"
echo "已抽出 $(find "$outdir" -maxdepth 1 -type f -name '*.png' | wc -l) 帧，帧率 $fps"
