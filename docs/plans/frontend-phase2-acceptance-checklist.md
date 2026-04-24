# WeatherPlanner Frontend Phase 2 Acceptance Checklist

## Goal

这份清单用于人工验收当前前端第二阶段增强后的页面体验与跨页链路。
当前验收范围固定为：

- `ChatWorkbenchPage`
- `SchedulerListPage`
- `SchedulerTaskDetailPage`
- `ArtifactBundleDetailPage`
- `ExecutionDetailPage`

不在本轮验收范围内：

- 独立会话/任务历史页
- 独立模板页(skills)
- dashboard / settings / global chart 页

## Preconditions

开始验收前，默认满足下面条件：

1. 后端可用，聊天和调度接口能正常返回。
2. 前端当前基线为：
   - `npm test` 30/30 通过
   - `npm run lint` 通过
3. 当前支持中英文切换。

## A. App Shell

### A1. 顶层壳层

- 打开前端首页。
- 确认左侧固定导航、顶部 sticky header、底部 workspace rhythm 区都正常显示。
- 确认当前焦点卡会随着页面切换更新。

验收通过标准：

- 页面不是“纯联调骨架”，而是统一的产品化 shell。
- `Chat workbench / Scheduler tasks / Task detail` 三个导航切换时，当前焦点区文案同步变化。

### A2. 中英文切换

- 在英文模式下进入首页。
- 切到中文，再切回英文。

验收通过标准：

- 顶层壳层标题、聊天工作台、调度页标题都会同步切换。
- 不应出现明显中英文混杂的残留主文案。

## B. Chat Workbench

### B1. 成功态

输入建议：

- `提供秦皇岛的下周温度，并生成直方图`

检查点：

- 输入工作台、消息主舞台、support rail 都正常显示。
- assistant 响应里能看到：
  - `Response overview`
  - `Execution context`
  - `Outputs lane`
  - `Artifact lane`
- 图表区能正常出现。
- 结果包入口清楚可点击。

验收通过标准：

- 页面主次关系清楚，不是普通卡片堆叠。
- 成功态结果的摘要、图表、结果包入口能一眼区分。

### B2. Clarification 态

输入建议：

- `分析北京和上海温度相关性`

检查点：

- assistant 响应进入 `needs_clarification`。
- 页面里能看到 clarification 区块。
- 不会误显示成已完成结果。

验收通过标准：

- 追问态阅读路径明确。
- 用户能一眼知道“缺什么信息才能继续”。

### B3. Unsupported Chart 态

输入建议：

- `提供秦皇岛下周温度，并生成散点图`

检查点：

- 页面明确显示 unsupported-chart 失败提示。
- 不会偷偷降级成其他图型。

验收通过标准：

- 失败信息明确。
- 恢复建议可读。

### B4. 结果包详情入口

在成功态结果中：

- 打开结果包 explorer。
- 再点击 `Open full-page detail`。

验收通过标准：

- 可以进入 `ArtifactBundleDetailPage`。
- 返回后仍保持原有聊天上下文。

## C. Scheduler List

### C1. 列表概览

- 打开任务列表页。

检查点：

- `List overview`
- `Control lane`
- `Results lane`
- 搜索框和筛选按钮

验收通过标准：

- 列表概览、筛选区、任务结果区的阅读路径明确。

### C2. 筛选与搜索

- 试 `All tasks / Active / Never-run` 等筛选。
- 在搜索框中输入任务名关键词。

验收通过标准：

- 可见任务数量会随筛选和搜索变化。
- 空态、少量结果态都能正常显示。

### C3. 打开任务详情

- 从列表中打开一个任务。

验收通过标准：

- 能顺利进入 `SchedulerTaskDetailPage`。
- 当前焦点和页面标题同步切换。

## D. Scheduler Task Detail

### D1. 任务详情主结构

- 打开任一任务详情。

检查点：

- 顶部 hero 区
- `Focus overview`
- `Latest lane`
- `Main delivery zone`
- `History picker`

验收通过标准：

- 任务详情已经是完整工作区，而不是大杂烩。
- `latest / main / history` 三块主次分明。

### D2. Run Now

- 点击 `Run now`。

验收通过标准：

- 当前焦点能切到本次执行结果。
- `Run-now lane` 和当前 delivery summary 可见。
- 图表和 bundle 入口仍然可读。

### D3. 历史记录切换

- 在 `History picker` 里切换不同 execution。

验收通过标准：

- 选中态明显。
- 当前主区内容会跟着切换。
- 不会和 latest summary 混淆。

### D4. 结果包与执行详情入口

- 从当前焦点 execution 打开 bundle。
- 从当前焦点 execution 打开 execution detail。
- 从历史记录里的 execution 打开 execution detail。

验收通过标准：

- 入口明确可用。
- 当前上下文不会丢。

## E. Artifact Bundle Detail

### E1. 整页结果包详情

从聊天页或任务详情页进入：

- `ArtifactBundleDetailPage`

检查点：

- bundle title
- handoff context
- artifact list
- preview area
- visualization handoff

验收通过标准：

- 结果包详情看起来是独立对象，不再只是临时弹层。
- artifact / preview / charts 的主次清楚。

### E2. 返回链路

- 从 bundle detail 返回原页面。

验收通过标准：

- 如果来自聊天页，就回到聊天页。
- 如果来自任务详情页，就回到任务详情页。
- 如果来自执行详情页，就回到执行详情页。

## F. Execution Detail

### F1. 整页单次执行详情

从任务详情页进入：

- `ExecutionDetailPage`

检查点：

- 顶部 execution hero
- context 区
- 主图/交付区
- bundle 入口

验收通过标准：

- 单次执行现在已经可以独立阅读。
- 不需要留在任务详情页里才能理解当前执行。

### F2. 执行详情中的结果包入口

- 在执行详情页中打开 bundle detail。
- 再返回执行详情页。

验收通过标准：

- `ExecutionDetailPage -> ArtifactBundleDetailPage -> ExecutionDetailPage` 闭环正常。
- 返回后仍在同一条 execution 上下文里。

## G. Visual Quality

### G1. 切换体验

在下面几个入口之间来回切换：

- `ChatWorkbenchPage`
- `SchedulerListPage`
- `SchedulerTaskDetailPage`
- `ExecutionDetailPage`
- `ArtifactBundleDetailPage`

验收通过标准：

- 页面切换不应生硬。
- 不应出现明显闪烁、文案跳层、旧层残留感。

### G2. 视觉统一性

重点观察：

- shell
- 状态 badge
- 主按钮 / 次按钮
- 图表区
- 结果包区
- 空态 / 错误态 / clarification 态

验收通过标准：

- 这 5 页已经像同一个产品，而不是 5 个独立页面拼起来。

## Current Sign-off Suggestion

如果下面几项都通过，就可以认为当前前端第二阶段进入“阶段性可验收”状态：

1. 中英文切换稳定。
2. 聊天三态稳定。
3. 调度列表 -> 任务详情稳定。
4. 任务详情 -> 执行详情稳定。
5. 任务详情 / 执行详情 -> 结果包详情稳定。
6. 返回链路不丢上下文。
7. 页面切换与整体观感达到当前阶段预期。
