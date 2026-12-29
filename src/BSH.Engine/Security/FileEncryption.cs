// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.IO;
using System.Security.Cryptography;
using Serilog;

namespace Brightbits.BSH.Engine.Security;

/// <summary>
/// Encrypts and decrypts files with tamper protection. A file has a header and chunks of 64 KiB:
/// <code>
/// "BSHENC" 0x00 0x02 | iterations (4, big-endian) | password salt (16) | file salt (32) | key check (32)
/// AES-256-GCM ciphertext | tag (16)    repeated, only the last chunk can be shorter
/// </code>
/// HKDF derives the file key and the key check from the password key. All other header fields are part of
/// that derivation, so a changed header gives another key. The nonce holds the number of the chunk and marks
/// the last one, so chunks cannot be moved, removed, or added. It never repeats, because the random file
/// salt gives every file its own key.
/// </summary>
public static class FileEncryption
{
    internal const int ChunkSize = 64 * 1024;
    internal const int TagSize = 16;
    internal const int HeaderSize = KeyCheckOffset + KeyCheckSize;

    private const int IterationsOffset = 8;
    private const int PasswordSaltOffset = IterationsOffset + sizeof(int);
    private const int FileSaltOffset = PasswordSaltOffset + EncryptionKey.SaltSize;
    private const int FileSaltSize = 32;
    private const int KeyCheckOffset = FileSaltOffset + FileSaltSize;
    private const int KeyCheckSize = 32;
    private const int FileKeySize = 32;
    private const int NonceSize = 12;

    private static readonly ILogger Logger = Log.ForContext(typeof(FileEncryption));

    private static ReadOnlySpan<byte> Magic => "BSHENC\0\u0002"u8;

    private static ReadOnlySpan<byte> KeyPurpose => "BSH file encryption 2"u8;

    /// <summary>
    /// Returns the size of the encrypted file for content of the given size.
    /// </summary>
    public static long GetEncryptedSize(long contentSize)
    {
        // An empty file still has one chunk, so that its end is protected too.
        var chunks = Math.Max(1, (contentSize + ChunkSize - 1) / ChunkSize);
        return HeaderSize + contentSize + (chunks * TagSize);
    }

    /// <summary>
    /// Encrypts the file. Read and write errors are thrown, so that a backup can retry a locked file
    /// from a shadow copy and stop when the disk is full.
    /// </summary>
    public static void Encode(string sourceFile, string targetFile, EncryptionKey key)
    {
        ArgumentNullException.ThrowIfNull(key);

        var outputCreated = false;
        try
        {
            using var source = new FileStream(sourceFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var target = new FileStream(targetFile, FileMode.Create);
            outputCreated = true;
            Encode(source, target, key);
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "File {SourceFile} could not be encrypted.", sourceFile);
            if (outputCreated)
            {
                TryDeletePartialFile(targetFile);
            }

            throw;
        }
    }

    /// <summary>
    /// Decrypts the file. Returns false on any error, including a wrong password and changed or incomplete
    /// data. The target file is then deleted.
    /// </summary>
    public static bool Decode(string sourceFile, string targetFile, string password)
    {
        var outputCreated = false;
        try
        {
            using var source = new FileStream(sourceFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var target = new FileStream(targetFile, FileMode.Create);
            outputCreated = true;
            Decode(source, target, password);
            return true;
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "File {SourceFile} could not be decrypted.", sourceFile);
            if (outputCreated)
            {
                TryDeletePartialFile(targetFile);
            }

            return false;
        }
    }

    internal static void TryDeletePartialFile(string targetFile)
    {
        try
        {
            File.Delete(targetFile);
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "Partial output file {TargetFile} could not be deleted.", targetFile);
        }
    }

    private static void Encode(FileStream source, FileStream target, EncryptionKey key)
    {
        Span<byte> header = stackalloc byte[HeaderSize];
        Magic.CopyTo(header);
        BinaryPrimitives.WriteInt32BigEndian(header[IterationsOffset..], key.Iterations);
        key.Salt.CopyTo(header[PasswordSaltOffset..]);
        RandomNumberGenerator.Fill(header.Slice(FileSaltOffset, FileSaltSize));

        Span<byte> fileKey = stackalloc byte[FileKeySize];
        DeriveFileKey(key, header[..KeyCheckOffset], fileKey, header[KeyCheckOffset..]);
        target.Write(header);

        using var aes = new AesGcm(fileKey, TagSize);
        var output = new byte[ChunkSize + TagSize];
        ProcessChunks(source, ChunkSize, (nonce, content) =>
        {
            var tag = output.AsSpan(content.Length, TagSize);
            aes.Encrypt(nonce, content, output.AsSpan(0, content.Length), tag);
            target.Write(output, 0, content.Length + TagSize);
        });
    }

    private static void Decode(FileStream source, FileStream target, string password)
    {
        Span<byte> header = stackalloc byte[HeaderSize];
        if (source.ReadAtLeast(header, HeaderSize, throwOnEndOfStream: false) < HeaderSize || !header.StartsWith(Magic))
        {
            throw new InvalidDataException("The file does not have the header of an encrypted file.");
        }

        var iterations = BinaryPrimitives.ReadInt32BigEndian(header[IterationsOffset..]);
        if (iterations is < 1 or > EncryptionKey.MaximumIterations)
        {
            throw new InvalidDataException("The header of the encrypted file is damaged.");
        }

        var key = EncryptionKey.Derive(password, header.Slice(PasswordSaltOffset, EncryptionKey.SaltSize), iterations);
        Span<byte> fileKey = stackalloc byte[FileKeySize];
        Span<byte> keyCheck = stackalloc byte[KeyCheckSize];
        DeriveFileKey(key, header[..KeyCheckOffset], fileKey, keyCheck);
        if (!CryptographicOperations.FixedTimeEquals(keyCheck, header[KeyCheckOffset..]))
        {
            throw new CryptographicException("The password is wrong or the header of the encrypted file was changed.");
        }

        using var aes = new AesGcm(fileKey, TagSize);
        var output = new byte[ChunkSize];
        ProcessChunks(source, ChunkSize + TagSize, (nonce, chunk) =>
        {
            if (chunk.Length < TagSize)
            {
                throw new InvalidDataException("The encrypted file is incomplete.");
            }

            // This throws if the chunk was changed, moved, or is not the last one.
            var content = output.AsSpan(0, chunk.Length - TagSize);
            aes.Decrypt(nonce, chunk[..content.Length], chunk[content.Length..], content);
            target.Write(content);
        });
    }

    private delegate void ChunkAction(ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> chunk);

    /// <summary>
    /// Reads the stream in chunks of the given size, one chunk ahead to know which one is the last. An empty
    /// stream has one empty chunk.
    /// </summary>
    private static void ProcessChunks(FileStream source, int size, ChunkAction process)
    {
        Span<byte> nonce = stackalloc byte[NonceSize];
        nonce.Clear();
        var current = new byte[size];
        var next = new byte[size];
        var currentLength = source.ReadAtLeast(current, size, throwOnEndOfStream: false);

        for (var number = 0UL; ; number++)
        {
            var nextLength = currentLength == size ? source.ReadAtLeast(next, size, throwOnEndOfStream: false) : 0;
            var isLast = nextLength == 0;
            nonce[0] = isLast ? (byte)1 : (byte)0;
            BinaryPrimitives.WriteUInt64BigEndian(nonce[(NonceSize - sizeof(ulong))..], number);
            process(nonce, current.AsSpan(0, currentLength));
            if (isLast)
            {
                return;
            }

            (current, next) = (next, current);
            currentLength = nextLength;
        }
    }

    private static void DeriveFileKey(EncryptionKey key, ReadOnlySpan<byte> header, Span<byte> fileKey, Span<byte> keyCheck)
    {
        Span<byte> info = stackalloc byte[KeyPurpose.Length + KeyCheckOffset];
        KeyPurpose.CopyTo(info);
        header.CopyTo(info[KeyPurpose.Length..]);

        Span<byte> output = stackalloc byte[FileKeySize + KeyCheckSize];
        HKDF.DeriveKey(HashAlgorithmName.SHA256, key.Bytes, output, header.Slice(FileSaltOffset, FileSaltSize), info);
        output[..FileKeySize].CopyTo(fileKey);
        output[FileKeySize..].CopyTo(keyCheck);
    }
}
