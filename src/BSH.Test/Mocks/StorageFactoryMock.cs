// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using Brightbits.BSH.Engine.Contracts;
using Brightbits.BSH.Engine.Contracts.Storage;
using Brightbits.BSH.Engine.Providers.Ports;

namespace BSH.Test.Mocks;

public class StorageFactoryMock : IStorageFactory
{
    private readonly IStorageProvider storageProvider;
    private readonly IStorageProvider currentStorageProvider;

    /// <param name="storageProvider">Used for every target.</param>
    /// <param name="currentStorageProvider">Used for the current target instead, for example before a medium switch.</param>
    public StorageFactoryMock(IStorageProvider storageProvider = null, IStorageProvider currentStorageProvider = null)
    {
        this.storageProvider = storageProvider ?? new StorageMock();
        this.currentStorageProvider = currentStorageProvider ?? this.storageProvider;
    }

    public IStorageProvider GetCurrentStorageProvider() => currentStorageProvider;

    public IStorageProvider CreateStorageProvider(IConfigurationManager configuration) => storageProvider;
}
