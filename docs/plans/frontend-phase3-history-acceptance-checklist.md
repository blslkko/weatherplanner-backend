# WeatherPlanner Frontend Phase 3 History Acceptance Checklist

## Goal

这份清单用于人工验收当前“会话/任务历史”第一版。

当前验收范围固定为：

- `HistoryHubPage`
- `SchedulerTaskDetailPage`
- `ExecutionDetailPage`
- `ArtifactBundleDetailPage`

## Preconditions

开始验收前，默认满足：

1. 后端服务正常运行
2. 会话历史目录已启用服务器端持久化
3. 当前自动化基线为：
   - 后端 `dotnet test` 通过
   - 前端 `npm test` 通过
   - 前端 `npm run lint` 通过

## A. History Hub

### A1. 顶层入口

- 从左侧导航进入 `History hub`

验收通过标准：

- 顶层导航可正常进入历史页
- 页面标题、当前焦点和 shell 文案正常切换

### A2. 会话轨

检查点：

- `Conversation lane`
- 最近会话列表
- 当前会话 transcript workspace
- turn 切换按钮

验收通过标准：

- 可以看到已持久化的 session list
- 选中会话后可看到对应 turns
- 切换 turn 时，当前消息、交付摘要和结果包入口跟着变化

### A3. 会话轨结果包入口

- 从选中的 turn 打开 bundle detail
- 再返回历史页

验收通过标准：

- 可以进入 `ArtifactBundleDetailPage`
- 返回后仍回到历史页
- 原有 session / turn 焦点不丢失

### A4. 任务轨

检查点：

- `Task lane`
- task list
- task history workspace
- recent executions 列表

验收通过标准：

- 任务轨和会话轨边界清楚
- 选中任务后能看到最近执行记录
- 切换 execution 后，详情内容同步变化

## B. Cross-Page Flows

### B1. History -> Task Detail -> Back

- 从历史页任务轨打开任务详情
- 再返回历史页

验收通过标准：

- 可正常进入 `SchedulerTaskDetailPage`
- 返回后仍回到历史页
- 原有 task 焦点保留

### B2. History -> Execution Detail -> Back

- 从历史页任务轨打开执行详情
- 再返回历史页

验收通过标准：

- 可正常进入 `ExecutionDetailPage`
- 返回后仍回到历史页
- 原有 execution 焦点保留

### B3. History -> Execution Detail -> Bundle Detail -> Back

- 从历史页打开执行详情
- 再从执行详情打开结果包详情
- 依次返回

验收通过标准：

- `ExecutionDetailPage -> ArtifactBundleDetailPage -> ExecutionDetailPage` 闭环正常
- 再回到历史页时，原有 task / execution 焦点仍保留

## C. Persistence

### C1. 服务重启后的会话历史

- 先产生一条新的聊天会话
- 重启后端服务
- 再进入历史页查看会话轨

验收通过标准：

- 新会话仍然存在
- transcript turn 仍可回看
- 不需要依赖浏览器内存才能看到历史

## D. Language

### D1. 中英文切换

- 在历史页切换中英文

验收通过标准：

- 历史页 shell、轨道标题、空态、按钮和上下文文案会同步切换
- 不应出现明显英文残留或乱码主文案

## Sign-off Suggestion

如果下面几项都成立，可以认为“第三阶段第一步：历史页落地”已通过验收：

1. 历史页顶层入口稳定
2. 会话轨稳定
3. 任务轨稳定
4. 跨页返回不丢焦点
5. 服务重启后会话历史仍可回看
6. 中英文切换正常
