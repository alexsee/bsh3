// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Threading;

namespace Brightbits.BSH.Engine.Security;

/// <summary>
/// A key derived from a password. The derivation is slow on purpose, so a result is kept in memory and all
/// files of a job share it. Every file derives its own key from it, see <see cref="FileEncryption"/>.
/// </summary>
public sealed class EncryptionKey
{
    /// <summary>
    /// The work factor that OWASP recommends for PBKDF2 with HMAC-SHA-256. Every file and every password
    /// verifier stores its own value, so this can be raised without a new format.
    /// </summary>
    internal const int DefaultIterations = 600_000;

    /// <summary>
    /// The lowest work factor that a password verifier may have. Do not raise it together with the default,
    /// because the saved verifiers of existing users would no longer accept their password.
    /// </summary>
    internal const int MinimumVerifierIterations = 600_000;

    // A manipulated file must not block the application for minutes.
    internal const int MaximumIterations = 10_000_000;

    internal const int SaltSize = 16;

    private const int KeySize = 32;
    private const int MaximumCachedKeys = 32;

    private static readonly Lock CacheLock = new();
    private static readonly Dictionary<(string Password, string Salt, int Iterations), EncryptionKey> Cache = [];

    private readonly byte[] salt;
    private readonly byte[] key;

    private EncryptionKey(byte[] salt, int iterations, byte[] key)
    {
        this.salt = salt;
        this.key = key;
        Iterations = iterations;
        Id = "key:" + Convert.ToHexStringLower(salt);
    }

    /// <summary>
    /// Tells keys apart. It contains only the random salt, so it says nothing about the password.
    /// </summary>
    public string Id { get; }

    internal int Iterations { get; }

    internal ReadOnlySpan<byte> Salt => salt;

    internal ReadOnlySpan<byte> Bytes => key;

    /// <summary>
    /// Derives a key with a new random salt.
    /// </summary>
    public static EncryptionKey Create(string password)
    {
        return Derive(password, RandomNumberGenerator.GetBytes(SaltSize), DefaultIterations);
    }

    /// <summary>
    /// Derives the key that a file or a verifier describes.
    /// </summary>
    public static EncryptionKey Derive(string password, ReadOnlySpan<byte> salt, int iterations)
    {
        ArgumentNullException.ThrowIfNull(password);

        var cacheKey = (password, Convert.ToHexStringLower(salt), iterations);
        lock (CacheLock)
        {
            if (Cache.TryGetValue(cacheKey, out var cached))
            {
                return cached;
            }

            var saltBytes = salt.ToArray();
            var key = new EncryptionKey(
                saltBytes, iterations, Rfc2898DeriveBytes.Pbkdf2(password, saltBytes, iterations, HashAlgorithmName.SHA256, KeySize));
            if (Cache.Count >= MaximumCachedKeys)
            {
                Cache.Clear();
            }

            Cache.Add(cacheKey, key);
            return key;
        }
    }
}
