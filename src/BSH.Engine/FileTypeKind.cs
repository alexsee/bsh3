// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Brightbits.BSH.Engine.Security;

namespace Brightbits.BSH.Engine;

/// <summary>
/// Storage encoding of a file version (fileversiontable.fileType).
/// The local filesystem storage writes 1/2/8, FTP storage writes 3/4/7. Older releases wrote 6 and 5 for
/// encrypted files. These files keep their type and format until the user removes the encryption.
/// </summary>
public enum FileTypeKind
{
    Unknown = 0,

    /// <summary>Plain copy on local filesystem storage ("Regular copy").</summary>
    RegularCopy = 1,

    /// <summary>Compressed copy on local filesystem storage.</summary>
    Compressed = 2,

    /// <summary>Plain copy on FTP storage ("Stored copy").</summary>
    StoredCopy = 3,

    /// <summary>Compressed copy on FTP storage.</summary>
    StoredCompressed = 4,

    /// <summary>Encrypted copy of an older release on FTP storage.</summary>
    StoredEncrypted = 5,

    /// <summary>Encrypted copy of an older release on local filesystem storage.</summary>
    Encrypted = 6,

    /// <summary>Encrypted copy with tamper protection on FTP storage.</summary>
    StoredAuthenticated = 7,

    /// <summary>Encrypted copy with tamper protection on local filesystem storage.</summary>
    Authenticated = 8
}

public static class FileTypeKindExtensions
{
    public static FileTypeKind ToFileTypeKind(this int value)
    {
        return Enum.IsDefined(typeof(FileTypeKind), value) ? (FileTypeKind)value : FileTypeKind.Unknown;
    }

    public static FileTypeKind ToFileTypeKind(this string value)
    {
        return int.TryParse(value, out var number) ? number.ToFileTypeKind() : FileTypeKind.Unknown;
    }

    /// <summary>
    /// Returns the format of an encrypted file, or null for a file that is not encrypted.
    /// </summary>
    public static EncryptionFormat? GetEncryptionFormat(this FileTypeKind kind)
    {
        return kind switch
        {
            FileTypeKind.StoredEncrypted or FileTypeKind.Encrypted => EncryptionFormat.Legacy,
            FileTypeKind.StoredAuthenticated or FileTypeKind.Authenticated => EncryptionFormat.Authenticated,
            _ => null
        };
    }
}
