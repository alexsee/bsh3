// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Threading.Tasks;
using BSH.MainApp.Contracts.Services;

namespace BSH.Test.Fakes;

public class FakeOrchestrationService : IOrchestrationService
{
    public virtual Task InitializeAsync() => Task.CompletedTask;

    public virtual Task StartAsync(bool turnOn = false) => Task.CompletedTask;

    public virtual Task StopAsync(bool turnOff = false) => Task.CompletedTask;

    public virtual Task RefreshAutomationAsync() => Task.CompletedTask;
}
