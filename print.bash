#!/usr/bin/env bash

OUTPUT_MODE="clipboard"
OUTPUT_FILE=""
BASE_DIR="src"
SEPARATOR=$(printf '=%.0s' {1..60})
FILES=(
     "src/docs/ARCHITECTURE.md"
    # "src/docs/hld/MOD-01-Core-Storage.md"
    # "src/docs/hld/MOD-02-Calc.md"
    # "src/docs/hld/MOD-03-Injections.md"
     "src/docs/hld/MOD-04-Report.md"
    # "src/docs/hld/MOD-05-Settings.md"
    # "src/docs/hld/MOD-06-Host-Shell.md"
    # "src/docs/LLD.md"
    # "src/docs/skill1.md"
    # "src/InsulinBridge.Blazor/App.razor"
    # "src/InsulinBridge.Blazor/Components/Calc/CalcPanel.razor"
    # "src/InsulinBridge.Blazor/Components/Injections/InjectionForm.razor"
    # "src/InsulinBridge.Blazor/Components/Injections/InjectionPanel.razor"
    # "src/InsulinBridge.Blazor/Components/Layout/MainLayout.razor"
    # "src/InsulinBridge.Blazor/Components/Pages/Home.razor"
     "src/InsulinBridge.Blazor/Components/Report/ReportPanel.razor"
     "src/InsulinBridge.Blazor/Components/Report/ReportPanel.razor.css"
    # "src/InsulinBridge.Blazor/Components/Routes.razor"
    # "src/InsulinBridge.Blazor/Components/Settings/SettingsPanel.razor"
    # "src/InsulinBridge.Blazor/Components/Shared/DailySummaryBar.razor"
    # "src/InsulinBridge.Blazor/Components/Shared/IobHoverBadge.razor"
    # "src/InsulinBridge.Blazor/_Imports.razor"
    # "src/InsulinBridge.Blazor/Program.cs"
    # "src/InsulinBridge.Blazor/Services/LocalizationService.cs"
    # "src/InsulinBridge.Blazor/Services/ServerEventBus.cs"
    # "src/InsulinBridge.Blazor/Services/TabulatorInterop.cs"
    # "src/InsulinBridge.Blazor/Services/TimeZoneService.cs"
    # "src/InsulinBridge.Blazor/wwwroot/css/app.css"
     "src/InsulinBridge.Blazor/wwwroot/js/chartjs-interop.js"
    # "src/InsulinBridge.Blazor/wwwroot/js/datetime-interop.js"
    # "src/InsulinBridge.Blazor/wwwroot/js/report-chart.js"
    # "src/InsulinBridge.Blazor/wwwroot/js/tabulator-interop.js"
    # "src/InsulinBridge.Core/IInjectionStore.cs"
    # "src/InsulinBridge.Core/InsulinCalculator.cs"
    # "src/InsulinBridge.Core/Models.cs"
    # "src/InsulinBridge.Core/SqliteLogStore.cs"
)
# Parse flags and positional file arguments
while [[ $# -gt 0 ]]; do
    case "$1" in
        -o|--output)
            # Check if the next argument exists and isn't another flag
            if [[ -n "$2" && "$2" != -* ]]; then
                OUTPUT_MODE="file"
                OUTPUT_FILE="$2"
                shift 2
            else
                OUTPUT_MODE="console"
                shift
            fi
            ;;
        -h|--help)
            echo "Usage: $0 [-o [output_file]] [file1 file2 ...]"
            echo "   or: find src -name '*.razor' | $0 [-o [output_file]]"
            echo ""
            echo "Options:"
            echo "  -o, --output [file]   Print to console, or write to [file] if provided"
            echo "                        (Default without -o: copy to clipboard)"
            exit 0
            ;;
        -*)
            echo "Unknown option: $1" >&2
            exit 1
            ;;
        *)
            FILES+=("$1")
            shift
            ;;
    esac
done

# 1. Check if file paths are being piped via stdin
if [[ ! -t 0 ]]; then
    while IFS= read -r line; do
        line="${line%,}"
        [[ -n "$line" ]] && FILES+=("$line")
    done
fi

# 2. Fallback to hardcoded list if neither piped input nor CLI args were provided
if [[ ${#FILES[@]} -eq 0 ]]; then
    FILES=(
    )
fi

generate_output() {
    for filepath in "${FILES[@]}"; do
        if [[ ! -f "$filepath" ]]; then
            echo "WARNING: File not found -> $filepath" >&2
            continue
        fi

        rel_path="${filepath#$BASE_DIR/}"
        
        echo "$SEPARATOR"
        echo "FILE: $rel_path"
        echo "$SEPARATOR"
        cat "$filepath"
        echo ""
    done
}

copy_to_clipboard() {
    if command -v wl-copy &> /dev/null; then
        wl-copy
    elif command -v xclip &> /dev/null; then
        xclip -selection clipboard
    elif command -v xsel &> /dev/null; then
        xsel --clipboard --input
    elif command -v pbcopy &> /dev/null; then
        pbcopy
    elif command -v clip.exe &> /dev/null; then
        clip.exe
    else
        echo "ERROR: No clipboard utility found (install xclip, xsel, or wl-clipboard)." >&2
        return 1
    fi
}

case "$OUTPUT_MODE" in
    clipboard)
        if generate_output | copy_to_clipboard; then
            echo "Output copied to clipboard." >&2
        fi
        ;;
    console)
        generate_output
        ;;
    file)
        if generate_output > "$OUTPUT_FILE"; then
            echo "Output written to $OUTPUT_FILE" >&2
        fi
        ;;
esac


# this is to get the filelist
# find src \( -name "obj" -o -name "bin" \) -prune -o   -type f \( -name "*.cs" -o -name "*.razor" -o -name "*.css" -o -name "*.js" -o -name "*.md" \)   -printf '    "%p"\n' | sort
