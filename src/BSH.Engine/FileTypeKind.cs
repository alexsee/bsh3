// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;

namespace Brightbits.BSH.Engine;

/// <summary>
/// Storage encoding of a file version (fileversiontable.fileType).
/// The local filesystem storage writes 1/2/6, FTP storage writes 3/4/5.
/// </summary>
public enum FileTypeKind
{
    Unknown = 0,

    RegularCopy = 1,

    Compressed = 2,

    StoredCopy = 3,

    StoredCompressed = 4,

    StoredEncrypted = 5,

    Encrypted = 6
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
}
