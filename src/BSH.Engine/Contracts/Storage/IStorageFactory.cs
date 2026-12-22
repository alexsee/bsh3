// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using Brightbits.BSH.Engine.Providers.Ports;

namespace Brightbits.BSH.Engine.Contracts.Storage;

public interface IStorageFactory
{
    IStorageProvider GetCurrentStorageProvider();

    /// <summary>
    /// Creates a provider for the target in <paramref name="configuration"/>, which may not be the current one.
    /// </summary>
    IStorageProvider CreateStorageProvider(IConfigurationManager configuration);
}
