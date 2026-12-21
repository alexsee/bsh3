// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using Brightbits.BSH.Engine.Providers.Ports;

namespace BSH.Test.Mocks;

public class VssClientMock : IVssClient
{
    private readonly bool shouldCopy;

    public int CopyCalls { get; private set; }

    public List<string> DestinationFiles { get; } = [];

    /// <summary>
    /// Runs before the copy, for example to release a lock that only a real shadow copy can read through.
    /// </summary>
    public Action BeforeCopy { get; set; }

    public VssClientMock(bool shouldCopy = false)
    {
        this.shouldCopy = shouldCopy;
    }

    public bool CopyFile(string fileName, string destFileName)
    {
        CopyCalls++;
        DestinationFiles.Add(destFileName);
        BeforeCopy?.Invoke();

        if (shouldCopy && File.Exists(fileName))
        {
            File.Copy(fileName, destFileName, true);
            return true;
        }

        return false;
    }
}
