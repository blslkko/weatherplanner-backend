# WeatherPlanner Frontend Phase 2 Document Index

## Purpose

这份索引用于把前端第二阶段相关文档集中起来，方便后续维护、验收和第三阶段继续推进时快速定位。

## Recommended Reading Order

1. 项目总览与路线
   - [PLAN.md](H:/WeatherPlanner/docs/plans/PLAN.md)
2. 回归基线与页面地图
   - [regression-baseline-and-test-strategy.md](H:/WeatherPlanner/docs/plans/regression-baseline-and-test-strategy.md)
3. API baseline 与固定 payload 关系
   - [api-regression-baseline.md](H:/WeatherPlanner/docs/demos/api-regression-baseline.md)
4. 前端第二阶段阶段总结
   - [frontend-phase2-stage-summary.md](H:/WeatherPlanner/docs/plans/frontend-phase2-stage-summary.md)
5. 前端第二阶段人工验收清单
   - [frontend-phase2-acceptance-checklist.md](H:/WeatherPlanner/docs/plans/frontend-phase2-acceptance-checklist.md)

## What Each Document Answers

### `PLAN.md`

- 项目是什么
- 当前能力边界是什么
- 下一阶段大方向是什么

### `regression-baseline-and-test-strategy.md`

- 当前后端与前端基线到哪一步
- 固定回归样例有哪些
- 自动化测试如何分层
- 当前正式页面与独立详情页如何划分

### `api-regression-baseline.md`

- 真实 API 回归脚本怎么跑
- 当前固定 payload 覆盖哪些场景
- 固定 payload 如何支撑前端联调

### `frontend-phase2-stage-summary.md`

- 前端第二阶段已经稳定下来的页面地图是什么
- 哪些跨页链路已经锁住
- 哪些范围被明确后置

### `frontend-phase2-acceptance-checklist.md`

- 人工验收要验哪些页面
- 每个页面具体看什么
- 哪些跨页返回链必须验证

## Current Recommended Use

- 继续维护现有 5 个页面时，先看阶段总结和回归基线。
- 排查固定 payload 与页面联调关系时，先看 API baseline。
- 做人工验收或交接时，直接用验收清单。
- 准备进入前端第三阶段时，先通读这 5 份文档，再定新页面或新能力范围。
