window.ibDatetime = {
    commitAndBlur: function (el) {
        if (!el) return "";
        const val = el.value || "";
        el.dispatchEvent(new Event("change", { bubbles: true }));
        try { el.blur(); } catch (_) { }
        return val;
    },
    openPicker: function (input) {
        if (!input) return;
        try {
            if (typeof input.showPicker === "function") {
                input.showPicker();
                return;
            }
        } catch (err) {
            console.warn("showPicker failed, fallback to focus/click:", err);
        }
        try { input.focus({ preventScroll: true }); } catch (_) { }
        try { input.click(); } catch (_) { }
    }
};
