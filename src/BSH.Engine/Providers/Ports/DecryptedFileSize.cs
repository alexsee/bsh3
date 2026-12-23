// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

namespace Brightbits.BSH.Engine.Providers.Ports;

/// <summary>
/// Sizes of a decrypted file and its encrypted original in bytes.
/// </summary>
/// <param name="Size">Size of the decrypted file.</param>
/// <param name="EncryptedSize">Size of the encrypted file, or null if only the decrypted file exists.</param>
public readonly record struct DecryptedFileSize(long Size, long? EncryptedSize);
