// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;

namespace Brightbits.BSH.Engine.Models;

/// <summary>
/// A backup that contains a file, and the modified date of the file in that backup.
/// </summary>
public sealed record AvailableFileVersion(VersionDetails Backup, DateTime Modified);
