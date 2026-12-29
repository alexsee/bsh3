// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Globalization;
using System.Security.Cryptography;
using Brightbits.BSH.Engine.Contracts;

namespace Brightbits.BSH.Engine.Security;

/// <summary>
/// Sets, checks, and removes the password of the backup encryption. The configuration is copied to the backup
/// medium, so it must not make guessing the password cheaper than an encrypted file does. It therefore holds a
/// verifier made from the same slowly derived key:
/// <code>1$iterations$salt$check</code>
/// </summary>
public static class BackupPassword
{
    private const string VerifierVersion = "1";
    private const int CheckSize = 32;

    private static ReadOnlySpan<byte> VerifierPurpose => "BSH password verifier 1"u8;

    /// <summary>
    /// Turns on the encryption with a new password. It applies to the next backup.
    /// </summary>
    public static void EnableEncryption(IConfigurationManager configurationManager, string password)
    {
        ArgumentNullException.ThrowIfNull(configurationManager);
        ArgumentException.ThrowIfNullOrEmpty(password);

        configurationManager.EncryptPassVerifier = CreateVerifier(EncryptionKey.Create(password));
        configurationManager.EncryptPassMD5 = "";
        configurationManager.Compression = 0;
        configurationManager.Encrypt = 1;
    }

    /// <summary>
    /// Turns off the encryption after all files were decrypted.
    /// </summary>
    public static void DisableEncryption(IConfigurationManager configurationManager)
    {
        ArgumentNullException.ThrowIfNull(configurationManager);

        configurationManager.Encrypt = 0;
        configurationManager.EncryptPassVerifier = "";
        configurationManager.EncryptPassMD5 = "";
    }

    /// <summary>
    /// Returns whether the password belongs to the configured encryption.
    /// </summary>
    public static bool IsCorrect(IConfigurationManager configurationManager, string password)
    {
        ArgumentNullException.ThrowIfNull(configurationManager);

        if (string.IsNullOrEmpty(password))
        {
            return false;
        }

        // The MD5 value of an older release is only used until the first correct password replaces it.
        return string.IsNullOrEmpty(configurationManager.EncryptPassVerifier)
            ? string.Equals(Hash.GetMD5Hash(password), configurationManager.EncryptPassMD5, StringComparison.Ordinal)
            : FindKey(configurationManager.EncryptPassVerifier, password) != null;
    }

    public static string CreateVerifier(EncryptionKey key)
    {
        return string.Join(
            '$',
            VerifierVersion,
            key.Iterations.ToString(CultureInfo.InvariantCulture),
            Convert.ToBase64String(key.Salt),
            Convert.ToBase64String(GetCheck(key)));
    }

    /// <summary>
    /// Returns the key that the verifier was made from, or null if the password is wrong or the verifier is damaged.
    /// </summary>
    public static EncryptionKey FindKey(string verifier, string password)
    {
        // The key also encrypts new files. An imported configuration must not weaken it.
        var parts = verifier.Split('$');
        if (parts.Length != 4
            || parts[0] != VerifierVersion
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var iterations)
            || iterations is < EncryptionKey.MinimumVerifierIterations or > EncryptionKey.MaximumIterations)
        {
            return null;
        }

        Span<byte> salt = stackalloc byte[EncryptionKey.SaltSize];
        Span<byte> check = stackalloc byte[CheckSize];
        if (!Convert.TryFromBase64String(parts[2], salt, out var saltLength) || saltLength != salt.Length
            || !Convert.TryFromBase64String(parts[3], check, out var checkLength) || checkLength != check.Length)
        {
            return null;
        }

        var key = EncryptionKey.Derive(password, salt, iterations);
        return CryptographicOperations.FixedTimeEquals(GetCheck(key), check) ? key : null;
    }

    private static byte[] GetCheck(EncryptionKey key)
    {
        var check = new byte[CheckSize];
        HKDF.DeriveKey(HashAlgorithmName.SHA256, key.Bytes, check, [], VerifierPurpose);
        return check;
    }
}
