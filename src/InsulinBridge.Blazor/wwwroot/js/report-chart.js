window.ibReportChart = (function () {
    const states = new Map();
    function draw(canvas, state) {
        const ctx = canvas.getContext("2d"), w = canvas.width, h = canvas.height;
        const pad = { top: 20, right: 24, bottom: 36, left: 48 };
        const plotW = w - pad.left - pad.right, plotH = h - pad.top - pad.bottom;
        ctx.clearRect(0, 0, w, h);
        const pts = state.glucosePoints || [], bars = state.doseBars || [];
        const maxBg = Math.max(18, ...pts.map(p => p.bg || 0));
        const bgToY = bg => pad.top + plotH * (1 - Math.min(bg, maxBg) / maxBg);
        ctx.fillStyle = "rgba(46, 160, 67, 0.12)";
        ctx.fillRect(pad.left, bgToY(state.targetHigh ?? 10.0), plotW, Math.max(2, bgToY(state.targetLow ?? 4.0) - bgToY(state.targetHigh ?? 10.0)));
        ctx.strokeStyle = "#94a3b8"; ctx.beginPath(); ctx.moveTo(pad.left, pad.top); ctx.lineTo(pad.left, pad.top + plotH); ctx.lineTo(pad.left + plotW, pad.top + plotH); ctx.stroke();
        const hits = [];
        const maxUnits = Math.max(12, ...bars.map(b => b.units || 0));
        bars.forEach((b, i) => {
            const x = pad.left + (plotW * (i + 0.5)) / Math.max(bars.length, 1);
            const bh = (plotH * 0.35) * (b.units / maxUnits), y = pad.top + plotH - bh;
            ctx.fillStyle = "rgba(37, 99, 235, 0.45)"; ctx.fillRect(x - 6, y, 12, bh);
            hits.push({ px: x, py: y, text: `Dose ${b.units}U | Carbs ${b.carbs}g | ${b.t} | ${b.purpose || ""}` });
        });
        if (pts.length > 0) {
            ctx.strokeStyle = "#dc2626"; ctx.lineWidth = 2; ctx.beginPath();
            pts.forEach((p, i) => { const x = pad.left + (plotW * i) / Math.max(pts.length - 1, 1), y = bgToY(p.bg); if (i === 0) ctx.moveTo(x, y); else ctx.lineTo(x, y); hits.push({ px: x, py: y, text: `BG ${p.bg} mmol/L (${p.type}) | ${p.t} | ${p.purpose || ""}` }); });
            ctx.stroke();
            pts.forEach((p, i) => { const x = pad.left + (plotW * i) / Math.max(pts.length - 1, 1), y = bgToY(p.bg); ctx.fillStyle = "#dc2626"; ctx.beginPath(); ctx.arc(x, y, 4, 0, Math.PI * 2); ctx.fill(); });
        }
        if (state.hover) {
            const tip = state.hover.text; ctx.font = "12px sans-serif";
            const tw = Math.min(w - 20, ctx.measureText(tip).width + 16);
            const tx = Math.min(w - tw - 8, Math.max(8, state.hover.px + 10)), ty = Math.max(8, state.hover.py - 28);
            ctx.fillStyle = "rgba(15, 23, 42, 0.92)"; ctx.fillRect(tx, ty, tw, 24);
            ctx.fillStyle = "#fff"; ctx.fillText(tip, tx + 8, ty + 16);
        }
        state.hits = hits;
    }
    return {
        render: function (canvasId, data) {
            const canvas = document.getElementById(canvasId); if (!canvas) return;
            const state = { ...data, hover: null, hits: [] }; states.set(canvasId, state); draw(canvas, state);
            canvas.onmousemove = function (e) {
                const r = canvas.getBoundingClientRect();
                const mx = (e.clientX - r.left) * (canvas.width / r.width), my = (e.clientY - r.top) * (canvas.height / r.height);
                let best = null, bestD = 22;
                for (const h of state.hits) { const d = Math.hypot(mx - h.px, my - h.py); if (d < bestD) { bestD = d; best = h; } }
                state.hover = best; draw(canvas, state);
            };
            canvas.onmouseleave = function () { state.hover = null; draw(canvas, state); };
        }
    };
})();
