// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Security.Cryptography;
using Serilog;

namespace Brightbits.BSH.Engine.Security;

/// <summary>
/// Reads files that releases before schema 13 encrypted. This format is weak: its key derivation is fast,
/// equal files are stored equally, and changed files are not reliably detected. New files use
/// <see cref="FileEncryption"/>.
/// </summary>
public static class LegacyEncryption
{
    private static readonly ILogger Logger = Log.ForContext(typeof(LegacyEncryption));

    private static readonly byte[] KeySalt = [0xA1, 0x41, 0xC4, 0xF5, 0x23, 0x70, 0xBF, 0x52];
    private static readonly byte[] IVSalt = [0x47, 0x80, 0x22, 0xFF, 0x12, 0xE7, 0xF1, 0x39];

    /// <summary>
    /// Decrypts the file. Returns false on any error, including most wrong passwords.
    /// </summary>
    public static bool Decode(string sourceFile, string targetFile, string password)
    {
        var outputCreated = false;
        try
        {
            // These parameters must never change, because existing backups depend on them.
#pragma warning disable S5344 // The low number of rounds is part of the old format. New files use FileEncryption.
            var key = Rfc2898DeriveBytes.Pbkdf2(password, KeySalt, 1000, HashAlgorithmName.SHA1, 32);
            var iv = Rfc2898DeriveBytes.Pbkdf2(password, IVSalt, 1000, HashAlgorithmName.SHA1, 16);
#pragma warning restore S5344

            using var aes = Aes.Create();
            using var transform = aes.CreateDecryptor(key, iv);
            using var inFileStream = new FileStream(sourceFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var outFileStream = new FileStream(targetFile, FileMode.Create);
            outputCreated = true;
            using var cryptStream = new CryptoStream(outFileStream, transform, CryptoStreamMode.Write);
            inFileStream.CopyTo(cryptStream);

            return true;
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "File {SourceFile} could not be decrypted.", sourceFile);
            if (outputCreated)
            {
                FileEncryption.TryDeletePartialFile(targetFile);
            }

            return false;
        }
    }
}
