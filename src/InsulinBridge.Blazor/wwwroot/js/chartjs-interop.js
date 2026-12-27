window.ibChartJs = (function () {
    const curveCharts = new Map();
    const monitorCharts = new Map();

    function destroyIfExists(map, id) {
        if (map.has(id)) {
            map.get(id).destroy();
            map.delete(id);
        }
    }

    return {
        // 模块 1：可拖拽参数曲线调节器（Chart.js + chartjs-plugin-dragdata）
        initDraggableCurve: function (canvasId, options, dotNetRef, callbackMethod) {
            const canvas = document.getElementById(canvasId);
            if (!canvas || typeof Chart === "undefined") return;
            destroyIfExists(curveCharts, canvasId);

            const labels = options.labels || [];
            const data = (options.values || []).slice();
            const minVal = options.min ?? 0;
            const maxVal = options.max ?? 10;
            const lockLastToZero = !!options.lockLastToZero;
            const enforceMonotonic = options.monotonic || "none"; // "none" | "inc" | "dec"

            const chart = new Chart(canvas.getContext("2d"), {
                type: "line",
                data: {
                    labels: labels,
                    datasets: [{
                        label: options.label || "Curve",
                        data: data,
                        borderColor: options.color || "#0284c7",
                        backgroundColor: options.fillColor || "rgba(2,132,199,0.16)",
                        fill: true,
                        tension: options.stepped ? 0 : (options.tension ?? 0.35),
                        stepped: !!options.stepped,
                        pointRadius: 6,
                        pointHoverRadius: 8,
                        pointBackgroundColor: "#ffffff",
                        pointBorderColor: options.color || "#0284c7",
                        pointBorderWidth: 2
                    }]
                },
                options: {
                    responsive: true,
                    maintainAspectRatio: false,
                    animation: false,
                    scales: {
                        y: { min: minVal, max: maxVal, grid: { color: "#e2e8f0" } },
                        x: { grid: { color: "#f1f5f9" } }
                    },
                    plugins: {
                        legend: { display: false },
                        dragData: {
                            round: options.round ?? 2,
                            showTooltip: true,
                            dragX: false,
                            onDragStart: function (e, datasetIndex, index) {
                                if (lockLastToZero && index === data.length - 1) return false;
                                return true;
                            },
                            onDrag: function (e, datasetIndex, index, value) {
                                let clamped = Math.max(minVal, Math.min(maxVal, value));
                                if (lockLastToZero && index === data.length - 1) clamped = 0;
                                chart.data.datasets[datasetIndex].data[index] = clamped;
                                return clamped;
                            },
                            onDragEnd: function (e, datasetIndex, index, value) {
                                const arr = chart.data.datasets[datasetIndex].data;
                                if (lockLastToZero && arr.length > 0) arr[arr.length - 1] = 0;
                                if (enforceMonotonic === "inc") {
                                    for (let i = 1; i < arr.length; i++) {
                                        if (arr[i] < arr[i - 1]) arr[i] = arr[i - 1];
                                    }
                                } else if (enforceMonotonic === "dec") {
                                    for (let i = 1; i < arr.length; i++) {
                                        if (arr[i] > arr[i - 1]) arr[i] = arr[i - 1];
                                    }
                                }
                                chart.update();
                                if (dotNetRef && callbackMethod) {
                                    dotNetRef.invokeMethodAsync(callbackMethod, arr.map(Number));
                                }
                            }
                        }
                    }
                }
            });

            curveCharts.set(canvasId, chart);
        },

        // 模块 2：时序监控报表（Chart.js + Luxon Time Scale + 虚线预测连接）
        initTimeSeriesMonitor: function (canvasId, payload) {
            const canvas = document.getElementById(canvasId);
            if (!canvas || typeof Chart === "undefined") return;
            destroyIfExists(monitorCharts, canvasId);

            const tz = payload.timeZone || "America/Toronto";
            const windowHours = payload.windowHours || 24;
            const spanGapMs = payload.spanGapMs ?? (1000 * 60 * 30); // 超过 30 分钟判定为断点
            const dashPattern = payload.dashPattern || [5, 5];       // 预测虚线样式 [实线长度, 空白长度]

            const bgPoints = (payload.glucosePoints || []).map(p => ({ x: p.timestampUtc, y: p.value }));
            const targetPoints = (payload.targetPoints || []).map(p => ({ x: p.timestampUtc, y: p.value }));
            const dosePoints = (payload.doseBars || []).map(p => ({ x: p.timestampUtc, y: p.value }));
            const iobPoints = (payload.iobPoints || []).map(p => ({ x: p.timestampUtc, y: p.value }));

            const now = luxon.DateTime.now().setZone(tz);
            const datasets = [
                {
                    label: payload.bgLabel || "BG (mmol/L)",
                    data: bgPoints,
                    borderColor: "#dc2626",
                    backgroundColor: "rgba(220,38,38,0.10)",
                    borderWidth: 2,
                    pointRadius: 3,
                    tension: 0.25,
                    spanGaps: true, // 允许跨断点连线，由 segment 动态控制虚实线
                    segment: {
                        borderDash: function (ctx) {
                            if (!ctx.p0 || !ctx.p1) return undefined;
                            const dt = Math.abs(ctx.p1.parsed.x - ctx.p0.parsed.x);
                            return dt > spanGapMs ? dashPattern : undefined;
                        },
                        borderColor: function (ctx) {
                            if (!ctx.p0 || !ctx.p1) return undefined;
                            const dt = Math.abs(ctx.p1.parsed.x - ctx.p0.parsed.x);
                            return dt > spanGapMs ? "rgba(220,38,38,0.55)" : "#dc2626";
                        }
                    },
                    yAxisID: "y"
                }
            ];

            if (targetPoints.length > 0) {
                datasets.push({
                    label: payload.targetLabel || "Target",
                    data: targetPoints,
                    borderColor: "#0ea5e9",
                    borderDash:[6, 4],
                    borderWidth: 1.5,
                    pointRadius: 0,
                    tension: 0.25,
                    spanGaps: true,
                    yAxisID: "y"
                });
            }

            if (dosePoints.length > 0) {
                datasets.push({
                    type: "bar",
                    label: payload.doseLabel || "Dose (U)",
                    data: dosePoints,
                    backgroundColor: "rgba(37,99,235,0.45)",
                    barThickness: 8,
                    yAxisID: "yDose"
                });
            }

            if (iobPoints.length > 0) {
                datasets.push({
                    label: payload.iobLabel || "Est. IOB (U)",
                    data: iobPoints,
                    borderColor: "#7c3aed",
                    backgroundColor: "rgba(124,58,237,0.12)",
                    borderWidth: 2,
                    pointRadius: 0,
                    pointHoverRadius: 4,
                    fill: true,
                    tension: 0.3,
                    spanGaps: true,
                    yAxisID: "yDose"
                });
            }            

            const chart = new Chart(canvas.getContext("2d"), {
                type: "line",
                data: { datasets: datasets },
                options: {
                    responsive: true,
                    maintainAspectRatio: false,
                    interaction: { mode: "nearest", intersect: false },
                    scales: {
                        x: {
                            type: "time",
                            min: now.minus({ hours: windowHours }).toMillis(),
                            max: now.toMillis(),
                            time: {
                                zone: tz,
                                unit: windowHours <= 6 ? "minute" : "hour",
                                displayFormats: {
                                    minute: "HH:mm",
                                    hour: "MM-dd HH:mm"
                                }
                            },
                            grid: { color: "#f1f5f9" }
                        },
                        // 位于 initTimeSeriesMonitor -> options.scales
                        yDose: {
                            type: "linear",
                            position: "left",          // 原为 "right"，现移至左侧
                            beginAtZero: true,
                            suggestedMax: 15,
                            title: { display: true, text: "Units (U)" },
                            grid: { color: "#f1f5f9" } // 主网格线跟随左轴
                        },
                        y: {
                            type: "linear",
                            position: "right",         // 原为 "left"，现移至右侧
                            suggestedMin: 3,
                            suggestedMax: 16,
                            title: { display: true, text: "mmol/L" },
                            grid: { drawOnChartArea: false } // 避免右轴网格线与左轴重叠
                        }
                    }
                }
            });

            monitorCharts.set(canvasId, chart);
        },

        setTimeWindow: function (canvasId, hours, timeZone) {
            const chart = monitorCharts.get(canvasId);
            if (!chart) return;
            const tz = timeZone || "America/Toronto";
            const now = luxon.DateTime.now().setZone(tz);
            chart.options.scales.x.min = now.minus({ hours: hours }).toMillis();
            chart.options.scales.x.max = now.toMillis();
            chart.options.scales.x.time.zone = tz;
            chart.options.scales.x.time.unit = hours <= 6 ? "minute" : "hour";
            chart.update();
        },

        destroy: function (canvasId) {
            destroyIfExists(curveCharts, canvasId);
            destroyIfExists(monitorCharts, canvasId);
        }
    };

})();
