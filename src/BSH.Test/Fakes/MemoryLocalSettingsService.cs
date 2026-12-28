// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;
using System.Threading.Tasks;
using BSH.MainApp.Contracts.Services;

namespace BSH.Test.Fakes;

/// <summary>
/// Keeps settings in memory without serializing them, so a value must be read with the type it was saved with.
/// </summary>
public class MemoryLocalSettingsService : ILocalSettingsService
{
    private readonly Dictionary<string, object?> settings = [];

    public virtual Task<T?> ReadSettingAsync<T>(string key)
    {
        if (!settings.TryGetValue(key, out var value))
        {
            return Task.FromResult(default(T));
        }

        return Task.FromResult((T?)value);
    }

    public virtual Task SaveSettingAsync<T>(string key, T value)
    {
        settings[key] = value;
        return Task.CompletedTask;
    }
}
