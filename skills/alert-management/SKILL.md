---
name: alert-management
description: Alert management workflow. Triggered when user wants to set, query, or manage reminders.
triggers:
  - 提醒
  - 闹钟
  - 通知
  - alert
  - 记得
  - 告诉我
---

# Alert Management Workflow (Reference)

## Applicable Scenarios

- Create a new alert/reminder
- Query existing alerts
- Delete an alert
- Modify an alert

## Suggested Steps (LLM can adjust based on situation)

### 1. Identify Action

From the query, determine:
- Create: User wants to set a new reminder
- Query: User wants to see existing reminders
- Delete: User wants to remove a reminder
- Modify: User wants to change an existing reminder

### 2. Extract Parameters

For Create:
- Trigger condition (e.g., "tomorrow if rain")
- Notification method
- Alert content

For Query:
- Filter criteria (if any)

### 3. Execute

Use AlertPlugin to perform the action.

### 4. Confirm Result

Provide clear confirmation to user.

## Related Tools

- AlertPlugin
