// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

namespace Brightbits.BSH.Cli;

/// <summary>
/// A problem the user can solve. Only the message is shown.
/// </summary>
public class CliException(string message) : Exception(message);
