// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using Brightbits.BSH.Engine.Providers.Ports;

namespace Brightbits.BSH.Engine.Contracts.Storage;

public interface IStorageFactory
{
    IStorageProvider GetCurrentStorageProvider();

    IStorageProvider CreateStorageProvider(IConfigurationManager configuration);
}
