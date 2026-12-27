动态胰岛素敏感系数（Dynamic ISF / BG Slope）是一种根据当前血糖（BG）水平动态调整胰岛素敏感度（mmol/L/U）的算法概念，常见于开源自动胰岛素输注系统（AID，如 AndroidAPS 或 Trio）及血糖模拟工具中。
你描述的曲线特征（单调向下、左高右低）完全符合人体真实的生理规律和动态 ISF 的核心逻辑： [1] (https://diabetesjournals.org/diabetes/article/74/Supplement_1/920-P/160499/920-P-The-Relationship-between-Glycemia-and)

1. 曲线形态与生理逻辑

• 血糖低时（曲线左侧，数值高）：此时细胞对胰岛素高度敏感，且体内反调节激素（如胰高血糖素、肾上腺素）可能处于待触发或刚启动状态。1U 胰岛素能降低更多的血糖（ISF 较大），算法会自动减少追加剂量，防止低血糖发生。
• 血糖高时（曲线右侧，数值低）：高血糖会引发暂时的“葡萄糖毒性（Glucotoxicity）”和胰岛素抵抗，导致胰岛素受体效率下降。1U 胰岛素能降低的血糖变少（ISF 变小），算法需要给予更积极的校正剂量才能把高血糖拉回目标范围。 [1] (https://zhuanlan.zhihu.com/p/465985502), [2] (https://diabetesjournals.org/diabetes/article/74/Supplement_1/920-P/160499/920-P-The-Relationship-between-Glycemia-and)

2. "Apply BG Slope Preset"（应用血糖斜率预设）的作用

在相关的血糖管理软件或配置文件（Profile）编辑器中，点击此按钮通常意味着将固定的线性 ISF（一条水平直线）转换为随血糖值变化的非线性/分段斜率曲线：
• 基准点锚定：系统通常会以你设定的目标血糖（Target BG，如 5.5 或 6.0 mmol/L）作为基准点，保留你原有的基础 ISF 值。
• 斜率衰减（Slope）：随着当前 BG 升高，预设会自动按既定斜率（常见为对数函数或线性衰减系数）逐步下调有效 ISF；当 BG 低于目标值时，则相应上调有效 ISF。
• 临床参考数据：根据闭环系统真实世界研究数据，当血糖在 5.5 mmol/L（100 mg/dL）附近时 ISF 处于峰值；升至 10.0 mmol/L（180 mg/dL）时 ISF 约下降一半；超过 16.7 mmol/L（300 mg/dL）时，有效 ISF 可能降至低血糖时的三分之一甚至更低。 [1] (https://diabetesjournals.org/diabetes/article/74/Supplement_1/920-P/160499/920-P-The-Relationship-between-Glycemia-and)

3. 使用时的注意事项

• 防止过度叠加（Insulin Stacking）：在高血糖右侧，由于 ISF 变小，系统计算的校正大剂量会显著增加。必须确保体内活性胰岛素（IOB）和胰岛素作用时间（DIA）设置准确，避免血糖回落进入左侧高敏感区后发生延迟性低血糖。
• 逐步微调：应用斜率预设后，建议先使用较保守的斜率系数（如调整比例 50%~80%），观察 2~3 天内高血糖回落的速度及餐后低血糖频率，再与医疗团队确认是否需要调整基准 ISF。 [1] (https://www.mdcalc.com/calc/10688/insulin-sensitivity-factor-calculator), [2] (https://physicians.nshealth.ca/sites/default/files/2024-07/Insulin%20Sensitivity%20Factor%20and%20Correction%20Boluses.pdf), [3] (https://wellness.parkonehealth.tw/carb-counting/), [4] (https://zhuanlan.zhihu.com/p/465985502), [5] (https://diabetesjournals.org/diabetes/article/74/Supplement_1/920-P/160499/920-P-The-Relationship-between-Glycemia-and)
如果你正在配置具体的闭环系统（如 AndroidAPS、Trio 或自建模拟模型），可以告诉我：
• 你使用的具体软件或算法名称
• 你当前的基准 ISF（mmol/L/U）与目标血糖
我可以帮你核对具体的参数映射或计算不同血糖区间下的等效校正剂量。
