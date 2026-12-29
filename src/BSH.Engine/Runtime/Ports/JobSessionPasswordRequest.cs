// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

namespace Brightbits.BSH.Engine.Runtime.Ports;

public readonly record struct JobSessionPasswordRequest(string Password, bool Persist);
