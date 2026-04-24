# WeatherPlanner 前端第二阶段增强计划

## 目标

在前端第一版完成的基础上，进入“增强体验与专题能力”阶段。

这一阶段不再以“打通主链”为目标，而是重点提升：

- 图表交互体验
- 结果包体验
- 分析工作台沉浸感
- 页面层级与信息密度

## 当前基础

第一版已经具备：

- 聊天工作台
- 调度任务列表
- 调度任务详情
- 结果包详情
- 单次执行详情展示
- 图表渲染链
- 图片预览
- 真实后端联调

因此第二阶段不再需要重新做主骨架，而是围绕已有页面继续增强。

## 第二阶段优先级

### P1：图表交互增强

这是最值得优先做的一组。

建议优先补：

- 图例开关进一步增强
- tooltip 内容更丰富
- 原始数据预览与图表状态联动
- 图表卡片工具栏的用户反馈
  - 复制成功提示
  - 打开结果包定位提示
  - 下载主文件操作反馈

目标：

- 图表不只是“能显示”
- 而是更像真正的数据分析组件

### P2：结果包体验增强

当前结果包已经能看，但还可以更像交付中心。

建议继续做：

- 图片查看模式更完整
- CSV 预览表格更强
- JSON 预览支持摘要/展开
- 文件与交互图双向跳转更明显
- 主产物、附属产物、推荐图表层级再优化

目标：

- 结果包不仅是文件列表
- 而是完整的“交付结果工作区”

### P3：分析仪表盘页

这是第二阶段里最有产品感的新增页面。

建议新增一页：

- 分析仪表盘页

它承接：

- 重点指标卡
- 主图表
- 补充图表
- 主产物入口
- 时间范围说明
- 地点范围说明

它不是替代聊天页，而是承接“分析完成后的深度查看”。

目标：

- 聊天页负责发起与回看
- 仪表盘页负责沉浸式分析体验

### P4：页面层级和状态体验再统一

当前主页面已经可用，但可以继续做一轮统一。

建议继续整理：

- loading / empty / error 态的视觉规范
- 主按钮与次按钮的层级
- 调度页与聊天页的状态语言统一
- 图表区与结果包区的视觉节奏统一

目标：

- 页面之间切换时体验更像一个产品，而不是几页能联调的独立页面

## 不在第二阶段优先做的事

以下内容建议先不放在第二阶段的第一优先级里：

- 新的大型后端主功能
- 地图 / 热力图 / 散点图 / 箱线图
- 外部前端 SDK
- 完整模板中心
- 历史会话系统重构

这些可以在第二阶段后半程或第三阶段再评估。

## 建议的实施顺序

推荐按这个顺序推进：

1. 图表交互增强
2. 结果包体验增强
3. 分析仪表盘页
4. 页面层级与状态体验统一

## 第二阶段完成标准

满足下面这些条件时，可以认为第二阶段基本完成：

1. 图表卡片具备成熟的交互反馈
2. 结果包详情具备更像交付中心的使用体验
3. 分析仪表盘页可以承接核心分析结果
4. 页面之间的状态语言和层级基本统一

## 推荐下一步

如果立刻继续开发，建议优先从这一项开始：

- 图表交互增强（P1）

这是第二阶段里投入最小、收益最大的起点。
## 2026-04-15 补充进展

围绕图表体验，这一轮已经提前完成了几项本来属于第二阶段前置收口的能力：

- 已支持的新图型：
  - `histogram_chart`
- 已明确拦截并提示的暂不支持图型：
  - `散点图`
  - `热力图`
  - `箱线图`
  - `雷达图`
  - `气泡图`
  - `地图 / 地理图`
- 前端现在已经能对“不支持图型”给出专门提示，而不是只显示普通错误文本
- 这套提示已经覆盖：
  - 聊天页
  - 任务详情页
  - 结果包详情

因此，第二阶段后续的重点不再是“先把不支持图型提示做出来”，而是继续集中在：

1. 图表交互增强
2. 结果包体验增强
3. 分析仪表盘页

## 2026-04-15 Additional unsupported-chart verification

A second round of real verification has now confirmed that unsupported chart requests remain consistent across all primary frontend paths.

Verified requests:
- `提供秦皇岛下周温度，并生成散点图。`
- `提供秦皇岛下周温度，并生成热力图。`
- scheduler creation + `run-now` + task detail + latest-execution for the heatmap request

Confirmed result:
- chat responses fail with a dedicated unsupported-chart message
- `run-now` uses the same unsupported-chart summary
- task detail uses the same unsupported-chart summary
- artifact bundle detail can continue showing the same dedicated notice card

Related artifacts:
- `unsupported_chart_round4_chat_scatter.json`
- `unsupported_chart_round4_chat_heatmap.json`
- `unsupported_chart_round4_chat_schedule_heatmap.json`
- `unsupported_chart_round4_run_now_heatmap.json`
- `unsupported_chart_round4_scheduler_detail_heatmap.json`
- `unsupported_chart_round4_scheduler_latest_execution_heatmap.json`
- `unsupported_chart_round4_summary.json`
