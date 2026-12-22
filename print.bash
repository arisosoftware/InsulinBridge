#!/usr/bin/env bash

BASE_DIR="work_ib"
SEPARATOR=$(printf '=%.0s' {1..60})

find "$BASE_DIR" -type f -name "*.cs" | sort | while IFS= read -r filepath; do
    # Strip the base directory prefix to match your original relative path output
    rel_path="${filepath#$BASE_DIR/}"
    
    echo "$SEPARATOR"
    echo "FILE: $rel_path"
    echo "$SEPARATOR"
    cat "$filepath"
    echo "" # Adds a newline in case a file doesn't end with one
done
