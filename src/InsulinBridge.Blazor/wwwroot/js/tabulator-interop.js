window.ibTabulator = (function () {
    const instances = new Map();

    // 1. 类型列：UTF-8 图标 (💉 / 📝)
    function formatRecordType(cell) {
        const val = (cell.getValue() || "").trim();
        if (val === "InsulinInject" || val.toLowerCase().includes("inject")) {
            return "<span title='Insulin Inject' style='font-size:1.15em;'>💉</span>";
        }
        if (val === "Checkpoint" || val.toLowerCase().includes("check")) {
            return "<span title='Checkpoint' style='font-size:1.15em;'>📝</span>";
        }
        return val;
    }

    // 2. 时间列：强制转换为多伦多东部时间 (America/Toronto)
    const torontoFormatter = new Intl.DateTimeFormat("en-CA", {
        timeZone: "America/Toronto",
        year: "numeric",
        month: "2-digit",
        day: "2-digit",
        hour: "2-digit",
        minute: "2-digit",
        hour12: false
    });

    function formatTorontoTime(cell) {
        const val = cell.getValue();
        if (!val) return "";
        const isoStr = (typeof val === "string" && !val.endsWith("Z") && !/[+-]\d{2}:?\d{2}$/.test(val))
            ? val + "Z"
            : val;
        const d = new Date(isoStr);
        if (isNaN(d.getTime())) return val;

        const parts = Object.fromEntries(
            torontoFormatter.formatToParts(d).map(p => [p.type, p.value])
        );
        const formatted = `${parts.year}-${parts.month}-${parts.day} ${parts.hour}:${parts.minute}`;
        return `<span title="UTC: ${val}">${formatted}</span>`;
    }

    function buildColumns(lang, dotNetRef) {
        const isEn = (lang || "").toLowerCase() === "en";
        return [
            {
                title: isEn ? "Time (Toronto)" : "时间 (多伦多)",
                field: "timestampUtc",
                width: 155,
                formatter: formatTorontoTime
            },
            {
                title: isEn ? "Type" : "类型",
                field: "recordType",
                width: 60,
                hozAlign: "center",
                formatter: formatRecordType
            },
            { title: isEn ? "BG" : "血糖", field: "glucoseMmol", width: 85 },
            { title: isEn ? "Units" : "剂量", field: "units", width: 85 },
            { title: isEn ? "Carbs" : "碳水", field: "carbsGrams", width: 85 },
            { title: isEn ? "Purpose" : "备注", field: "purpose", minWidth: 150 },
            {
                title: isEn ? "Action" : "操作",
                width: 125,
                hozAlign: "center",
                headerSort: false,
                formatter: () =>
                    "<div style='display:flex; gap:6px; justify-content:center;'>" +
                    "<button type='button' class='ib-btn ib-edit-btn' style='padding:2px 8px;'>Edit</button>" +
                    "<button type='button' class='ib-btn ib-edit-btn' style='padding:2px 8px;'>Del</button>" +
                    "</div>",
                cellClick: (e, cell) => {
                    const row = cell.getRow().getData();
                    if (!dotNetRef || !row || row.id == null) return;

                    if (e.target.closest(".ib-edit-btn")) {
                        dotNetRef.invokeMethodAsync("OnRowEdit", row.id);
                    } else if (e.target.closest(".ib-del-btn")) {
                        dotNetRef.invokeMethodAsync("OnRowDelete", row.id);
                    }
                }
            }
        ];
    }

    return {
        initOrReplace: function (elementId, rows, lang, dotNetRef) {
            const el = document.getElementById(elementId); if (!el) return;
            if (instances.has(elementId)) { instances.get(elementId).destroy(); instances.delete(elementId); }
            instances.set(elementId, new Tabulator("#" + elementId, {
                data: rows || [],
                layout: "fitColumns",
                height: "360px",
                columns: buildColumns(lang, dotNetRef)
            }));
        },
        setFilter: function (elementId, recordType, searchText) {
            const table = instances.get(elementId); if (!table) return;
            const q = (searchText || "").toLowerCase().trim();
            table.setFilter(d => (!recordType || recordType === "all" || d.recordType === recordType) && (!q || (d.purpose || "").toLowerCase().includes(q)));
        },
        destroy: function (elementId) {
            if (instances.has(elementId)) { instances.get(elementId).destroy(); instances.delete(elementId); }
        }
    };
})();
