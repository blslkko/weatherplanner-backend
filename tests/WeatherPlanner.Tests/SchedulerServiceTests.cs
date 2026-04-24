using Microsoft.Extensions.Logging.Abstractions;
using WeatherPlanner.Core.Models;
using WeatherPlanner.Infrastructure.Services;

namespace WeatherPlanner.Tests;

public class SchedulerServiceTests
{
    [Fact]
    public async Task CreateTaskAsyncShouldAllowWorkflowQueryWithoutSkillName()
    {
        var schedulerService = new SchedulerService(NullLogger<SchedulerService>.Instance);
        var request = new WeatherPlanner.Core.Interfaces.CreateTaskRequest
        {
            Name = "Weekly Weather Workflow",
            WorkflowQuery = "每周一查询北京、上海、深圳天气并导出报告",
            CronExpression = "0 0 9 ? * MON"
        };

        var task = await schedulerService.CreateTaskAsync(request);

        try
        {
            Assert.Equal(request.Name, task.Name);
            Assert.Equal(request.WorkflowQuery, task.WorkflowQuery);
            Assert.True(string.IsNullOrWhiteSpace(task.SkillName));
            Assert.True(task.IsActive);
            Assert.NotNull(task.NextRun);
        }
        finally
        {
            await schedulerService.DeleteTaskAsync(task.Id);
        }
    }

    [Fact]
    public async Task MarkTaskExecutedAsyncShouldUpdateLastRunAndNextRun()
    {
        var schedulerService = new SchedulerService(NullLogger<SchedulerService>.Instance);
        var task = await schedulerService.CreateTaskAsync(new WeatherPlanner.Core.Interfaces.CreateTaskRequest
        {
            Name = "Workflow Execution State",
            WorkflowQuery = "每周一执行天气工作流",
            CronExpression = "0 30 8 ? * MON"
        });

        var expectedNextRun = DateTime.UtcNow.AddDays(7);

        try
        {
            await schedulerService.MarkTaskExecutedAsync(task.Id, expectedNextRun);

            var storedTask = (await schedulerService.GetAllTasksAsync()).Single(t => t.Id == task.Id);

            Assert.NotNull(storedTask.LastRun);
            Assert.Equal(expectedNextRun, storedTask.NextRun);
            Assert.True(storedTask.LastRun <= DateTime.UtcNow);
        }
        finally
        {
            await schedulerService.DeleteTaskAsync(task.Id);
        }
    }

    [Fact]
    public async Task CreateTaskAsyncShouldBuildWorkflowQueryFromStructuredDefinition()
    {
        var schedulerService = new SchedulerService(NullLogger<SchedulerService>.Instance);
        var task = await schedulerService.CreateTaskAsync(new WeatherPlanner.Core.Interfaces.CreateTaskRequest
        {
            Name = "Structured Workflow",
            WorkflowDefinition = new WeatherPlanner.Core.Models.WeatherWorkflowDefinition
            {
                Targets =
                [
                    new WeatherPlanner.Core.Models.WeatherWorkflowTarget
                    {
                        City = "北京",
                        RelativeDayText = "明天"
                    },
                    new WeatherPlanner.Core.Models.WeatherWorkflowTarget
                    {
                        City = "上海",
                        RelativeDayText = "后天"
                    }
                ],
                IncludeExport = true,
                IncludeReport = true
            },
            CronExpression = "0 0 9 ? * MON"
        });

        try
        {
            Assert.NotNull(task.WorkflowDefinition);
            Assert.Contains("查询北京明天的天气", task.WorkflowQuery);
            Assert.Contains("查询上海后天的天气", task.WorkflowQuery);
            Assert.Contains("导出为csv文件", task.WorkflowQuery);
            Assert.Contains("形成报告", task.WorkflowQuery);
        }
        finally
        {
            await schedulerService.DeleteTaskAsync(task.Id);
        }
    }

    [Fact]
    public async Task SchedulerServiceShouldRestorePersistedTasksFromTaskStore()
    {
        var rootDirectory = Path.Combine(Path.GetTempPath(), "weatherplanner-scheduler-restore-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(rootDirectory);
        var taskStore = new JsonFileTaskStore(rootDirectory, NullLogger<JsonFileTaskStore>.Instance);
        var schedulerService = new SchedulerService(NullLogger<SchedulerService>.Instance, taskStore);

        var task = await schedulerService.CreateTaskAsync(new WeatherPlanner.Core.Interfaces.CreateTaskRequest
        {
            Name = "Persisted Workflow",
            WorkflowQuery = "查询北京明日早上8点天气",
            CronExpression = "0 0 20 * * ?"
        });

        var restoredService = new SchedulerService(NullLogger<SchedulerService>.Instance, taskStore);

        try
        {
            var restoredTask = await restoredService.GetTaskByIdAsync(task.Id);

            Assert.NotNull(restoredTask);
            Assert.Equal(task.WorkflowQuery, restoredTask!.WorkflowQuery);
            Assert.True(restoredTask.IsActive);
            Assert.NotNull(restoredTask.NextRun);
        }
        finally
        {
            await restoredService.DeleteTaskAsync(task.Id);
            Directory.Delete(rootDirectory, recursive: true);
        }
    }

    [Fact]
    public async Task UpdateTaskAsyncShouldPersistUpdatedCronAndWorkflowQuery()
    {
        var rootDirectory = Path.Combine(Path.GetTempPath(), "weatherplanner-scheduler-update-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(rootDirectory);
        var taskStore = new JsonFileTaskStore(rootDirectory, NullLogger<JsonFileTaskStore>.Instance);
        var schedulerService = new SchedulerService(NullLogger<SchedulerService>.Instance, taskStore);

        var task = await schedulerService.CreateTaskAsync(new WeatherPlanner.Core.Interfaces.CreateTaskRequest
        {
            Name = "Original Workflow",
            WorkflowQuery = "查询北京明日天气",
            CronExpression = "0 0 8 * * ?"
        });

        try
        {
            var updated = await schedulerService.UpdateTaskAsync(task.Id, new WeatherPlanner.Core.Interfaces.UpdateTaskRequest
            {
                Name = "Updated Workflow",
                WorkflowQuery = "查询上海明日天气",
                CronExpression = "0 0 20 * * ?"
            });

            var restoredService = new SchedulerService(NullLogger<SchedulerService>.Instance, taskStore);
            var restoredTask = await restoredService.GetTaskByIdAsync(task.Id);

            Assert.NotNull(updated);
            Assert.Equal("Updated Workflow", updated!.Name);
            Assert.Equal("查询上海明日天气", updated.WorkflowQuery);
            Assert.Equal("0 0 20 * * ?", updated.CronExpression);
            Assert.NotNull(updated.NextRun);

            Assert.NotNull(restoredTask);
            Assert.Equal("Updated Workflow", restoredTask!.Name);
            Assert.Equal("查询上海明日天气", restoredTask.WorkflowQuery);
            Assert.Equal("0 0 20 * * ?", restoredTask.CronExpression);
        }
        finally
        {
            await schedulerService.DeleteTaskAsync(task.Id);
            Directory.Delete(rootDirectory, recursive: true);
        }
    }

    [Fact]
    public async Task DuplicateTaskAsyncShouldCreatePausedCopyWithUniqueName()
    {
        var schedulerService = new SchedulerService(NullLogger<SchedulerService>.Instance);
        var sourceTask = await schedulerService.CreateTaskAsync(new WeatherPlanner.Core.Interfaces.CreateTaskRequest
        {
            Name = "Lifecycle Mainline",
            WorkflowDefinition = new WeatherPlanner.Core.Models.WeatherWorkflowDefinition
            {
                Targets =
                [
                    new WeatherPlanner.Core.Models.WeatherWorkflowTarget
                    {
                        City = "鍖椾含",
                        RelativeDayText = "鏄庡ぉ"
                    }
                ],
                IncludeExport = true
            },
            CronExpression = "0 0 8 * * ?",
            DefaultParams = new Dictionary<string, object>
            {
                ["unitSystem"] = "metric"
            }
        });

        ScheduledTask? firstDuplicate = null;
        ScheduledTask? secondDuplicate = null;

        try
        {
            firstDuplicate = await schedulerService.DuplicateTaskAsync(sourceTask.Id);
            secondDuplicate = await schedulerService.DuplicateTaskAsync(sourceTask.Id);

            Assert.NotNull(firstDuplicate);
            Assert.NotNull(secondDuplicate);
            Assert.NotEqual(sourceTask.Id, firstDuplicate!.Id);
            Assert.NotEqual(firstDuplicate.Id, secondDuplicate!.Id);
            Assert.Equal("Lifecycle Mainline Copy", firstDuplicate.Name);
            Assert.Equal("Lifecycle Mainline Copy 2", secondDuplicate.Name);
            Assert.False(firstDuplicate.IsActive);
            Assert.False(secondDuplicate.IsActive);
            Assert.Null(firstDuplicate.NextRun);
            Assert.Null(secondDuplicate.NextRun);
            Assert.Equal(sourceTask.WorkflowQuery, firstDuplicate.WorkflowQuery);
            Assert.Equal(sourceTask.CronExpression, firstDuplicate.CronExpression);
            Assert.NotSame(sourceTask.DefaultParams, firstDuplicate.DefaultParams);
            Assert.NotSame(sourceTask.WorkflowDefinition, firstDuplicate.WorkflowDefinition);
        }
        finally
        {
            if (secondDuplicate != null)
            {
                await schedulerService.DeleteTaskAsync(secondDuplicate.Id);
            }

            if (firstDuplicate != null)
            {
                await schedulerService.DeleteTaskAsync(firstDuplicate.Id);
            }

            await schedulerService.DeleteTaskAsync(sourceTask.Id);
        }
    }

    [Fact]
    public async Task ResumeTaskAsyncShouldReschedulePausedTaskAfterServiceRestart()
    {
        var rootDirectory = Path.Combine(Path.GetTempPath(), "weatherplanner-scheduler-resume-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(rootDirectory);
        var taskStore = new JsonFileTaskStore(rootDirectory, NullLogger<JsonFileTaskStore>.Instance);
        var schedulerService = new SchedulerService(NullLogger<SchedulerService>.Instance, taskStore);

        var task = await schedulerService.CreateTaskAsync(new WeatherPlanner.Core.Interfaces.CreateTaskRequest
        {
            Name = "Paused Workflow",
            WorkflowQuery = "查询北京明日天气",
            CronExpression = "0 0 20 * * ?"
        });

        try
        {
            await schedulerService.PauseTaskAsync(task.Id);

            var restoredService = new SchedulerService(NullLogger<SchedulerService>.Instance, taskStore);
            await restoredService.ResumeTaskAsync(task.Id);
            var resumedTask = await restoredService.GetTaskByIdAsync(task.Id);

            Assert.NotNull(resumedTask);
            Assert.True(resumedTask!.IsActive);
            Assert.NotNull(resumedTask.NextRun);

            await restoredService.DeleteTaskAsync(task.Id);
        }
        finally
        {
            if (Directory.Exists(rootDirectory))
            {
                Directory.Delete(rootDirectory, recursive: true);
            }
        }
    }
}
