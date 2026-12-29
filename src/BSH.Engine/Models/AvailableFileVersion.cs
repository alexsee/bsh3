// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;

namespace Brightbits.BSH.Engine.Models;

public sealed record AvailableFileVersion(VersionDetails Backup, DateTime Modified);
