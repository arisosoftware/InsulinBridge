#!/usr/bin/env bash
set -euo pipefail

usage() {
  echo "Usage: $0 <target_dir> [output_file] [arch_doc]" >&2
  echo "Example: $0 ./InsulinBridge context.txt ARCHITECTURE.md" >&2
  exit 1
}

[[ $# -ge 1 ]] || usage

TARGET_DIR="$1"
OUT_FILE="${2:-/dev/stdout}"
ARCH_DOC="${3:-}"

[[ -d "$TARGET_DIR" ]] || { echo "Error: directory not found: $TARGET_DIR" >&2; exit 1; }

tmp_out="$(mktemp)"
trap 'rm -f "$tmp_out"' EXIT

if [[ -n "$ARCH_DOC" ]]; then
  if [[ -f "$ARCH_DOC" ]]; then
    {
      echo "=== ARCH: $ARCH_DOC ==="
      cat "$ARCH_DOC"
      echo ""
    } >> "$tmp_out"
  else
    echo "Warning: arch doc not found, skipping: $ARCH_DOC" >&2
  fi
fi

file_count=0
while IFS= read -r -d '' file; do
  rel_path="${file#"$TARGET_DIR"/}"
  {
    echo "----"
    echo "$rel_path"
    echo "----"
    cat "$file"
    echo ""
  } >> "$tmp_out"
  ((file_count++))
done < <(
  find "$TARGET_DIR" \
    \( -type d \( -name bin -o -name obj -o -name node_modules -o -name .git \) \) -prune -o \
    -type f \( -name '*.cs' -o -name '*.razor' -o -name '*.js' \) -print0 \
  | LC_ALL=C sort -z
)

if [[ "$OUT_FILE" == "/dev/stdout" ]]; then
  cat "$tmp_out"
else
  cp "$tmp_out" "$OUT_FILE"
  echo "Exported $file_count files -> $OUT_FILE ($(wc -c < "$OUT_FILE") bytes)" >&2
fi













# 用法与小贴士导出到文件并附带架构说明：Bashchmod +x export_src.sh
# ./export_src.sh . /tmp/bundle.txt docs/ARCHITECTURE.md
# 直接复制到剪贴板（Linux/X11 或 WSL/macOS 按需替换）：Bash./export_src.sh InsulinBridge.Blazor | xclip -selection clipboard
# 控制 Token 预算：如果整库太大，可先把 TARGET_DIR 缩小到具体子目录（如 InsulinBridge.Core），或用 find 的 -not -path '*Migrations*' 再筛一遍。