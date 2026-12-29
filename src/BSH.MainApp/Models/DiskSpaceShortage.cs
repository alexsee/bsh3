// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

namespace BSH.MainApp.Models;

public sealed record DiskSpaceShortage(bool IsBackupLocationFull, long RequiredBytes, long FreeBytes);
