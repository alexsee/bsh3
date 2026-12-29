// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.IO;
using System.Security.Cryptography;

namespace BSH.Test.Helpers;

/// <summary>
/// Encrypts files like the releases before schema 13. The application can only read this format. The fixed
/// values in LegacyEncryptionTests come from the original code and prove that this copy is exact.
/// </summary>
public static class LegacyFormat
{
    public static void Encode(string sourceFile, string targetFile, string password)
    {
        byte[] keySalt = [0xA1, 0x41, 0xC4, 0xF5, 0x23, 0x70, 0xBF, 0x52];
        byte[] ivSalt = [0x47, 0x80, 0x22, 0xFF, 0x12, 0xE7, 0xF1, 0x39];
        using var aes = Aes.Create();
        aes.Key = Rfc2898DeriveBytes.Pbkdf2(password, keySalt, 1000, HashAlgorithmName.SHA1, 32);
        var iv = Rfc2898DeriveBytes.Pbkdf2(password, ivSalt, 1000, HashAlgorithmName.SHA1, 16);
        File.WriteAllBytes(targetFile, aes.EncryptCbc(File.ReadAllBytes(sourceFile), iv));
    }
}
