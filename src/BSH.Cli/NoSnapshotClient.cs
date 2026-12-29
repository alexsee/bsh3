// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using Brightbits.BSH.Engine.Providers.Ports;

namespace Brightbits.BSH.Cli;

/// <summary>
/// Linux and macOS have no counterpart to the Volume Shadow Copy Service that works everywhere. A file
/// that cannot be read is reported as failed.
/// </summary>
public class NoSnapshotClient : IVssClient
{
    public bool CopyFile(string fileName, string destFileName) => false;
}
