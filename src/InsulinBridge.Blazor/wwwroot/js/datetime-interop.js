window.ibDatetime = {
    commitAndBlur: function (el) {
        if (!el) return "";
        const val = el.value || "";
        el.dispatchEvent(new Event("change", { bubbles: true }));
        try { el.blur(); } catch (_) {}
        return val;
    }
};
