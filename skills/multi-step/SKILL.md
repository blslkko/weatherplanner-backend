---
name: multi-step
description: Multi-step planning guide. Triggered when user wants to plan complex multi-step tasks.
triggers:
  - 帮我规划
  - 详细安排
  - 计划
  - 规划
---

# Multi-Step Planning Guide (Reference)

## When to Use

This skill is used when:
- User requests complex multi-step operations
- Query involves multiple tools or data sources
- User explicitly asks for "planning" or "arrangement"
- Task requires sequential execution of multiple steps

## Planning Approach

### 1. Break Down Task

Identify all necessary steps to complete the task:
- What data needs to be retrieved?
- What operations need to be performed?
- What is the logical order of steps?

### 2. Identify Required Skills

Determine which skills are needed:
- weather-query (for weather data)
- alert-management (for reminders)
- export (for data export)

### 3. Create Execution Plan

List steps in order with:
- Step number
- Description
- Tool/Plugin to use
- Parameters needed

### 4. Execute and Adapt

Execute steps sequentially.
If a step fails, decide whether to:
- Retry the step
- Skip and continue
- Abort and report error

### 5. Summarize Results

Provide a clear summary of what was accomplished.

## Example

User: "帮我规划一周出差，每天查目的地天气并设置提醒"

Plan:
1. Parse trip dates and cities
2. For each day:
   a. Query weather for that day's destination
   b. Based on weather, suggest alert
   c. Create alert if user confirms
3. Summarize all alerts created

## Notes

- LLM has full autonomy to deviate from suggestions if needed
- Skills are reference materials, not constraints
- Complex tasks can combine multiple skills
