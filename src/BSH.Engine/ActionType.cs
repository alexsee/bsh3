// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

namespace Brightbits.BSH.Engine;

public enum ActionType
{
    Backup = 0,
    Restore = 1,
    Delete = 2,
    Modify = 3,
    Check = 4,
    Preview = 5
}

public static class ActionTypeExtensions
{
    /// <summary>
    /// Returns true if the action changes the backup medium. Restore and preview only read it.
    /// </summary>
    public static bool RequiresWriteAccess(this ActionType action) =>
        action is not (ActionType.Restore or ActionType.Preview);
}
