# WeatherPlanner 任务模式持久化设计

## 1. 目标

这份设计文档聚焦任务模式当前最高优先级缺口：任务与执行记录持久化。

目标不是一步到位做成复杂的任务平台，而是先把当前已经可用的“任务第一版”升级成“服务重启后仍可靠保留”的版本。

本设计明确采用两阶段思路：

- `V1`：基于本项目现有 `JsonFileSessionStore` 风格的文件持久化
- `V2`：如后续任务规模、查询需求或审计需求上升，再演进到数据库持久化

当前优先实现 `V1`。

## 2. 当前真实现状

当前任务模式的核心实现位于：

- [SchedulerService.cs](H:/WeatherPlanner/src/WeatherPlanner.Infrastructure/Services/SchedulerService.cs)
- [ScheduledWorkflowRunner.cs](H:/WeatherPlanner/src/WeatherPlanner.Infrastructure/Services/ScheduledWorkflowRunner.cs)
- [SchedulerController.cs](H:/WeatherPlanner/src/WeatherPlanner.Api/Controllers/SchedulerController.cs)

现状特点：

- Quartz 已接入，任务可以被真实调度
- `run-now` 已打通
- 执行后已有 `ScheduledExecutionRecord`
- 前端已消费 `scheduledTaskSummary / latestExecution / recentExecutions`

当前持久化短板也很明确：

- `SchedulerService` 使用 `_tasks` 和 `_executionRecords` 两个内存集合
- 后端重启后不能保证任务、最近执行、历史执行继续存在
- Quartz trigger 也没有从持久化快照恢复

## 3. 为什么优先选文件持久化 V1

项目里已经有一个成熟、风格一致的文件持久化实现：

- [JsonFileSessionStore.cs](H:/WeatherPlanner/src/WeatherPlanner.Infrastructure/Services/JsonFileSessionStore.cs)
- [ISessionStore.cs](H:/WeatherPlanner/src/WeatherPlanner.Core/Interfaces/ISessionStore.cs)

它的特点很适合作为任务持久化第一版参考：

- 已经在当前 API 中注册使用
- 用 `json + tmp 覆盖写入` 方式保证基础可靠性
- 目录结构简单，便于调试和联调
- 不引入新的数据库依赖
- 与当前“本地工作台 + 文件产物 + 演进式主线”风格一致

因此，任务模式持久化 `V1` 最合适的选择不是直接上数据库，而是：

- 抽象出新的任务存储接口
- 用 `JsonFileTaskStore` 落地
- 让 `SchedulerService` 从“内存真源”切换成“存储真源 + 内存缓存”

## 4. 设计目标

`V1` 必须满足：

1. 任务创建后，服务重启仍能恢复
2. 任务执行记录可保留并按任务读取
3. 最近执行可稳定用于前端列表页和详情页
4. 服务启动时能自动重建 Quartz trigger
5. 文件写入具备基础原子性，避免直接覆盖损坏

`V1` 暂不强求：

- 高并发多实例写入
- 复杂检索
- 跨节点调度一致性
- 完整审计轨迹

## 5. 目标结构

### 5.1 新接口

建议新增：

- `ITaskStore`

职责：

- 读取全部任务
- 按任务 ID 读取任务
- 保存任务
- 删除任务
- 读取任务执行记录
- 读取单条执行记录
- 追加执行记录

建议方法形态：

- `Task<IReadOnlyList<ScheduledTask>> ListTasksAsync()`
- `Task<ScheduledTask?> GetTaskAsync(string taskId)`
- `Task SaveTaskAsync(ScheduledTask task)`
- `Task DeleteTaskAsync(string taskId)`
- `Task<IReadOnlyList<ScheduledExecutionRecord>> ListExecutionRecordsAsync(string taskId, int limit = 50)`
- `Task<ScheduledExecutionRecord?> GetExecutionRecordAsync(string executionId)`
- `Task AppendExecutionRecordAsync(ScheduledExecutionRecord record)`

### 5.2 V1 实现

建议新增：

- `JsonFileTaskStore`

实现原则直接复用 `JsonFileSessionStore`：

- 目录自动创建
- `*.tmp` 写入后覆盖正式文件
- 内存缓存 + 文件读取双层
- `JsonSerializer` 统一序列化

## 6. 目录布局建议

建议放在：

- `App_Data/scheduler/tasks/`
- `App_Data/scheduler/executions/`

具体结构：

```text
App_Data/
  scheduler/
    tasks/
      {taskId}.json
    executions/
      {taskId}/
        {executionId}.json
```

原因：

- 任务与执行历史天然分层
- 按任务目录归档执行记录，便于局部读取
- 与会话快照目录风格一致

## 7. 数据模型建议

### 7.1 任务快照

继续复用当前 [ScheduledTask.cs](H:/WeatherPlanner/src/WeatherPlanner.Core/Models/ScheduledTask.cs)。

`V1` 建议在不破坏现有接口的前提下补充以下字段：

- `UpdatedAt`
- `PausedAt`
- `LastExecutionId`
- `LastSuccessfulExecutionId`
- `FailureCount`
- `LastError`

这些字段不是为了前端炫技，而是为了：

- 重启恢复后更快构建 `summary`
- 不必每次扫描整个执行目录才能知道最近状态
- 为后续失败重试和任务观测打基础

### 7.2 执行记录

继续复用现有 `ScheduledExecutionRecord`。

`V1` 不建议拆得过细，但建议确认以下内容都被持久化：

- `ExecutionId`
- `TaskId`
- `Status`
- `StartedAt`
- `CompletedAt`
- `DeliverySummary`
- `DeliveryDecision`
- `ArtifactBundle`
- `Visualizations`
- `Error`
- `SuggestedAction`

如果当前 `ScheduledExecutionRecord` 已包含这些，就不再新增独立“执行快照 DTO”。

## 8. 服务启动恢复流程

### 8.1 启动时恢复任务

`SchedulerService` 初始化时应执行：

1. 从 `ITaskStore` 读取全部任务
2. 装载到内存缓存
3. 对 `IsActive = true` 的任务重建 Quartz job 和 trigger
4. 根据 Quartz trigger 重新刷新 `NextRun`

### 8.2 最近执行恢复

无需在启动时把所有执行记录全量加载进内存。

建议策略：

- 任务列表页只依赖任务快照中的最近执行信息
- 详情页按任务再懒加载执行记录
- 单条执行详情按 executionId 读取文件

这能避免：

- 启动时扫描过多历史执行文件
- `_executionRecords` 变成新的内存瓶颈

## 9. SchedulerService 重构建议

当前 [SchedulerService.cs](H:/WeatherPlanner/src/WeatherPlanner.Infrastructure/Services/SchedulerService.cs) 里 `_tasks` 和 `_executionRecords` 还是主存储。

建议重构成：

- `_tasks`：仅作运行时缓存
- 执行记录：不再做全量内存主存储
- `ITaskStore`：成为真实持久化来源

推荐改法：

### 创建任务

- 创建 `ScheduledTask`
- 调 Quartz
- 更新 `NextRun`
- `SaveTaskAsync(task)`
- 同步更新缓存

### 暂停 / 恢复 / 删除

- 先操作 Quartz
- 再更新任务快照
- 再写回存储

### 标记执行完成

- 更新任务快照字段
- 追加执行记录文件
- 更新缓存中的任务摘要字段

## 10. API 与前端影响

理想情况下，这轮持久化改造不应改变现有 API 契约。

也就是说：

- `SchedulerController` 路由不变
- `ScheduledTaskSummary` 结构不变
- `latestExecution / recentExecutions` 的读取路径不变

这轮最应坚持的原则是：

**先提升可靠性，不同时重写前端协议。**

前端真正可见的变化应该只有：

- 服务重启后任务仍然存在
- 最近执行仍能读
- 历史执行仍能读

## 11. 与任务自然语言主线的关系

任务持久化不是独立功能，它会直接影响自然语言任务主线体验。

例如这类场景：

- `查询北京明日早上8点天气，并设置成任务每天晚上20时执行`

如果没有持久化：

- 用户今天创建了
- 服务重启一次就没了

那“自然语言任务模式”再聪明，也很难被用户认为真的可用。

所以任务持久化必须在自然语言任务适配大规模扩展前优先完成。

## 12. V1 不做什么

为了避免这一轮设计过重，明确以下内容不进入 `V1`：

- 多实例共享任务锁
- 基于数据库的复杂筛选和分页
- 任务版本回滚
- 细粒度审计日志表
- 自定义重试策略编辑

这些都可以放到 `V2`。

## 13. V1 测试建议

### 13.1 存储层

- 创建任务后生成对应任务文件
- 更新任务后文件内容同步变化
- 删除任务后文件删除
- 追加执行记录后生成对应 execution 文件

### 13.2 启动恢复

- 创建任务
- 重启服务
- 任务仍出现在列表页
- `NextRun` 已恢复
- `run-now` 仍可执行

### 13.3 历史执行读取

- 同一任务多次执行后
- 详情页仍能看到最近执行和历史执行
- 单次执行详情可单独读取

### 13.4 契约稳定

- 前端既有页面无需改 API 协议即可继续工作

## 14. 建议实施顺序

1. 新增 `ITaskStore`
2. 实现 `JsonFileTaskStore`
3. 在 `Program.cs` 注册 `JsonFileTaskStore`
4. 改造 `SchedulerService` 使用 `ITaskStore`
5. 补启动恢复逻辑
6. 补持久化专项测试

## 15. 结论

任务模式持久化的最佳下一步，不是直接上数据库，也不是继续堆更多调度语义，而是：

- 先复用项目已有的文件持久化模式
- 先把当前“可用第一版任务模式”升级成“服务重启后仍可靠”的版本

这一步做完后，后续再推进：

- 自然语言任务拆分
- 编辑任务
- 失败重试
- 更复杂的调度表达

都会更稳。
