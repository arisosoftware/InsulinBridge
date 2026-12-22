window.ibTabulator = (function () {
    const instances = new Map();
    function buildColumns(lang, dotNetRef) {
        const isEn = (lang || "").toLowerCase() === "en";
        return [
            { title: "ID", field: "id", width: 70 },
            { title: isEn ? "Type" : "类型", field: "recordType", width: 140 },
            { title: isEn ? "Time (UTC)" : "时间(UTC)", field: "timestampUtc", width: 195 },
            { title: isEn ? "BG" : "血糖", field: "glucoseMmol", width: 85 },
            { title: isEn ? "Units" : "剂量", field: "units", width: 85 },
            { title: isEn ? "Carbs" : "碳水", field: "carbsGrams", width: 85 },
            { title: isEn ? "Purpose" : "备注", field: "purpose", minWidth: 160 },
            {
                title: isEn ? "Action" : "操作", width: 90, formatter: () => "<button class='ib-del-btn'>Del</button>",
                cellClick: (e, cell) => { const row = cell.getRow().getData(); if (dotNetRef && row && row.id != null) dotNetRef.invokeMethodAsync("OnRowDelete", row.id); }
            }
        ];
    }
    return {
        initOrReplace: function (elementId, rows, lang, dotNetRef) {
            const el = document.getElementById(elementId); if (!el) return;
            if (instances.has(elementId)) { instances.get(elementId).destroy(); instances.delete(elementId); }
            instances.set(elementId, new Tabulator("#" + elementId, { data: rows || [], layout: "fitColumns", height: "360px", columns: buildColumns(lang, dotNetRef) }));
        },
        setFilter: function (elementId, recordType, searchText) {
            const table = instances.get(elementId); if (!table) return;
            const q = (searchText || "").toLowerCase().trim();
            table.setFilter(d => (!recordType || recordType === "all" || d.recordType === recordType) && (!q || (d.purpose || "").toLowerCase().includes(q)));
        },
        destroy: function (elementId) { if (instances.has(elementId)) { instances.get(elementId).destroy(); instances.delete(elementId); } }
    };
})();
