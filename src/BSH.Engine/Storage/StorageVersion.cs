// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Globalization;
using Brightbits.BSH.Engine.Contracts;

namespace Brightbits.BSH.Engine.Storage;

/// <summary>
/// Compares the version marker on the backup medium with the local database. A job raises the local
/// version before it updates the medium, so after an interruption the medium still has the last
/// version that was written there. That medium is unchanged and must be accepted.
/// </summary>
internal readonly record struct StorageVersion(int Current, int? LastWritten)
{
    public static StorageVersion FromConfiguration(IConfigurationManager configurationManager)
    {
        ArgumentNullException.ThrowIfNull(configurationManager);

        var current = int.TryParse(configurationManager.OldBackupPrevent, out var version) ? version : 0;
        if (int.TryParse(configurationManager.StorageVersionOnMedium, out var lastWritten))
        {
            return new StorageVersion(current, lastWritten);
        }

        // Releases before StorageVersionOnMedium did not record the written version. They blocked every
        // job after an interrupted update, so the medium can only be one version behind.
        return new StorageVersion(current, current - 1);
    }

    public bool Accepts(int marker) => marker == Current || marker == LastWritten;

    public static void SaveWritten(IConfigurationManager configurationManager, int version)
    {
        configurationManager.StorageVersionOnMedium = version.ToString(CultureInfo.InvariantCulture);
    }
}
