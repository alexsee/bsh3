// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Threading.Tasks;
using Brightbits.BSH.Engine.Runtime.Ports;

namespace BSH.Test.Fakes;

/// <summary>
/// Keeps the stored password in memory and counts the calls.
/// </summary>
public sealed class FakeStoredPasswordAdapter : IStoredPasswordAdapter
{
    public string StoredPassword { get; set; } = "";
    public int GetPasswordCalls { get; private set; }
    public int StorePasswordCalls { get; private set; }

    public Task<string> GetPasswordAsync()
    {
        GetPasswordCalls++;
        return Task.FromResult(StoredPassword);
    }

    public Task StorePasswordAsync(string password)
    {
        StorePasswordCalls++;
        StoredPassword = password;
        return Task.CompletedTask;
    }
}
