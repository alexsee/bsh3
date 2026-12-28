// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using BSH.MainApp.Services;
using BSH.Test.Fakes;
using NUnit.Framework;

namespace BSH.Test;

public class BrowserViewPreferencesServiceTests
{
    [Test]
    public async Task InfoPaneVisibleDefaultsToFalseWhenUnset()
    {
        var service = new BrowserViewPreferencesService(new MemoryLocalSettingsService());

        Assert.That(await service.GetInfoPaneVisibleAsync(), Is.False);
    }

    [Test]
    public async Task InfoPaneVisibleIsPersistedWhenChanged()
    {
        var settings = new MemoryLocalSettingsService();
        var service = new BrowserViewPreferencesService(settings);

        await service.SetInfoPaneVisibleAsync(true);

        Assert.That(await service.GetInfoPaneVisibleAsync(), Is.True);
        Assert.That(await settings.ReadSettingAsync<bool>(BrowserViewPreferencesService.InfoPaneVisibleSettingsKey), Is.True);

        await service.SetInfoPaneVisibleAsync(false);

        Assert.That(await service.GetInfoPaneVisibleAsync(), Is.False);
        Assert.That(await settings.ReadSettingAsync<bool>(BrowserViewPreferencesService.InfoPaneVisibleSettingsKey), Is.False);
    }

    [Test]
    public async Task InfoPaneVisibleIsRestoredFromExistingSettings()
    {
        var settings = new MemoryLocalSettingsService();
        await settings.SaveSettingAsync(BrowserViewPreferencesService.InfoPaneVisibleSettingsKey, true);

        var service = new BrowserViewPreferencesService(settings);

        Assert.That(await service.GetInfoPaneVisibleAsync(), Is.True);
    }

    [Test]
    public async Task RapidInfoPaneWritesPreserveLastValue()
    {
        var settings = new DelayedLocalSettingsService(TimeSpan.FromMilliseconds(40));
        var service = new BrowserViewPreferencesService(settings);

        var first = service.SetInfoPaneVisibleAsync(true);
        var second = service.SetInfoPaneVisibleAsync(false);
        await Task.WhenAll(first, second);

        Assert.That(await service.GetInfoPaneVisibleAsync(), Is.False);
        Assert.That(settings.WriteValues, Is.EqualTo(new[] { true, false }));
    }

    private sealed class DelayedLocalSettingsService(TimeSpan delay) : MemoryLocalSettingsService
    {
        public List<object?> WriteValues { get; } = [];

        public override async Task SaveSettingAsync<T>(string key, T value)
        {
            await Task.Delay(delay);
            await base.SaveSettingAsync(key, value);
            WriteValues.Add(value);
        }
    }
}
