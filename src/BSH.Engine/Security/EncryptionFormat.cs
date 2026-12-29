// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

namespace Brightbits.BSH.Engine.Security;

/// <summary>
/// The format of an encrypted file. The database records it for every file. It must not be guessed from the
/// content, because a changed file could then pass as one without tamper protection.
/// </summary>
public enum EncryptionFormat
{
    /// <summary>Written before schema 13, see <see cref="LegacyEncryption"/>. Only read.</summary>
    Legacy,

    /// <summary>Written by <see cref="FileEncryption"/>.</summary>
    Authenticated
}
