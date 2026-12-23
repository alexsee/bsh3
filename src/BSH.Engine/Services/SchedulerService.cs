// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Specialized;
using System.Threading.Tasks;
using Brightbits.BSH.Engine.Providers.Ports;
using Quartz;
using Quartz.Impl;
using Quartz.Impl.Matchers;
using Serilog;

namespace Brightbits.BSH.Engine.Services;

public class SchedulerService : ISchedulerAdapter
{
    private IScheduler scheduler;

    public void Start()
    {
        // The async bridges must not capture the context of a blocked UI caller.
        StartAsync().GetAwaiter().GetResult();
    }

    private async Task StartAsync()
    {
        if (this.scheduler != null && this.scheduler.IsShutdown)
        {
            this.scheduler = null;
        }

        if (this.scheduler == null)
        {
            var properties = new NameValueCollection {
                { "quartz.threadPool.maxConcurrency", "1" }
            };

            var factory = new StdSchedulerFactory(properties);
            this.scheduler = await factory.GetScheduler().ConfigureAwait(false);
        }

        await this.scheduler.Start().ConfigureAwait(false);
    }

    private static IJobDetail GetJob(Func<Task> action)
    {
        var job = JobBuilder.Create<RunActionJob>()
            .SetJobData(new JobDataMap
            {
                {"action", action}
            })
            .Build();

        return job;
    }

    public void ScheduleAutoBackup(Func<Task> action)
    {
        ScheduleRecurring(action, CronScheduleBuilder.CronSchedule("0 0 * * * ?"));
    }

    public void ScheduleOnce(Func<Task> action, DateTime time)
    {
        // Keep the one-shot trigger's default FireNow recovery: it has no later slot.
        var trigger = TriggerBuilder.Create()
            .StartAt(time)
            .Build();

        scheduler.ScheduleJob(GetJob(action), trigger).GetAwaiter().GetResult();
    }

    public void ScheduleHourly(Func<Task> action, DateTime time)
    {
        ScheduleRecurring(action, CronScheduleBuilder.CronSchedule("0 " + time.Minute + " * * * ?"));
    }

    public void ScheduleDaily(Func<Task> action, DateTime time)
    {
        ScheduleRecurring(action, CronScheduleBuilder.DailyAtHourAndMinute(time.Hour, time.Minute));
    }

    public void ScheduleWeekly(Func<Task> action, DateTime time)
    {
        ScheduleRecurring(action, CronScheduleBuilder.WeeklyOnDayAndHourAndMinute(time.DayOfWeek, time.Hour, time.Minute));
    }

    public void ScheduleMonthly(Func<Task> action, DateTime time)
    {
        ScheduleRecurring(action, CronScheduleBuilder.MonthlyOnDayAndHourAndMinute(time.Day, time.Hour, time.Minute));
    }

    private void ScheduleRecurring(Func<Task> action, CronScheduleBuilder schedule)
    {
        var trigger = TriggerBuilder.Create()
            .WithSchedule(schedule.WithMisfireHandlingInstructionDoNothing())
            .Build();

        scheduler.ScheduleJob(GetJob(action), trigger).GetAwaiter().GetResult();
    }

    public DateTime GetNextRun()
    {
        var result = GetNextRunAsync().GetAwaiter().GetResult();

        return result.LocalDateTime;
    }

    private async Task<DateTimeOffset> GetNextRunAsync()
    {
        var result = DateTimeOffset.MaxValue;

        var allTriggerKeys = await scheduler.GetTriggerKeys(GroupMatcher<TriggerKey>.AnyGroup()).ConfigureAwait(false);
        foreach (var triggerKey in allTriggerKeys)
        {
            var trigger = await scheduler.GetTrigger(triggerKey).ConfigureAwait(false);
            var nextFireTime = trigger?.GetNextFireTimeUtc();

            if (nextFireTime.HasValue && nextFireTime.Value < result)
            {
                result = nextFireTime.Value;
            }
        }

        return result;
    }

    public void Stop()
    {
        if (scheduler == null)
        {
            return;
        }

        StopAsync().GetAwaiter().GetResult();
    }

    private async Task StopAsync()
    {
        await scheduler.Shutdown().ConfigureAwait(false);
        scheduler = null;
    }

    private sealed class RunActionJob : IJob
    {
        async Task IJob.Execute(IJobExecutionContext context)
        {
            // The delegate is async. Awaiting it keeps this Quartz job alive until the
            // backup finishes. Logging the failure observes an exception after the first await.
            var action = context.MergedJobDataMap["action"] as Func<Task>;
            if (action == null)
            {
                return;
            }

            try
            {
                await action().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Scheduled backup failed.");
            }
        }
    }
}
