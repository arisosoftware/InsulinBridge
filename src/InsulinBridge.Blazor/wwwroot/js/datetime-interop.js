window.ibDatetime = {
    commitAndBlur: function (el) {
        if (!el) return "";
        const val = el.value || "";
        el.dispatchEvent(new Event("change", { bubbles: true }));
        try { el.blur(); } catch (_) {}
        return val;
    },
    openPicker: function (input) {
        if (!input) return;
        if (typeof input.showPicker === "function") {
            input.showPicker();
        } else {
            input.focus();
            input.click();
        }
    }
};