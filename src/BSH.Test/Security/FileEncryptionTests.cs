// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using Brightbits.BSH.Engine.Security;
using BSH.Test.Fakes;
using BSH.Test.Helpers;
using NUnit.Framework;

namespace BSH.Test.Security;

[Category("Smoke")]
public class FileEncryptionTests
{
    private const string Password = "pässword";
    private const int ChunkSize = 64 * 1024;
    private const int HeaderSize = 92;
    private const int TagSize = 16;
    private const int StoredChunkSize = ChunkSize + TagSize;

    // Deriving a key is slow on purpose, so the tests share one.
    private static readonly EncryptionKey Key = EncryptionKey.Create(Password);

    private string directory;

    [SetUp]
    public void SetUp() => directory = Directory.CreateTempSubdirectory("bsh-encryption-").FullName;

    [TearDown]
    public void TearDown() => TempDirectory.DeleteBestEffort(directory);

    [Test]
    public void EncodedFile_IsDecodedAndHasTheExpectedSize(
        [Values(0, 1, 16, ChunkSize - 1, ChunkSize, ChunkSize + 1, 2 * ChunkSize, (40 * ChunkSize) + 5)] int size)
    {
        var content = CreateContent(size);

        var stored = Encode(content);

        Assert.That(stored, Has.Length.EqualTo(FileEncryption.GetEncryptedSize(size)));
        Assert.That(Decode(stored), Is.True);
        Assert.That(File.ReadAllBytes(FilePath("decoded")).AsSpan().SequenceEqual(content), Is.True);
    }

    /// <summary>
    /// A file that the first release with this format wrote. It must stay readable.
    /// </summary>
    [Test]
    public void Decode_ReadsTheFixedFormat()
    {
        const string stored = "QlNIRU5DAAIACSfAY/Xg2wheUIogrXgsWmhUhEKH4E0+1ImZd+Qh3hgPT2dPzaicq33b1USBjZHhzFSGDgVvP9IKBX8mXpCy9iMhnw+RA/8A7Oy2X+SeoPXBTSa5GtbJd0vZ3XkTATlEnP3clW93Us48dWi21H24vGekdgt8aQ8FFPKGhg==";

        Assert.That(Decode(Convert.FromBase64String(stored), "format-password"), Is.True);
        Assert.That(File.ReadAllText(FilePath("decoded")), Is.EqualTo("BSH3 authenticated format"));
    }

    [Test]
    public void EqualFiles_AreStoredDifferently()
    {
        var content = CreateContent(100);

        var first = Encode(content);
        var second = Encode(content);

        Assert.That(first[..28], Is.EqualTo(second[..28]), "Files of one password share the slow key.");
        Assert.That(first[28..60], Is.Not.EqualTo(second[28..60]));
        Assert.That(first[HeaderSize..], Is.Not.EqualTo(second[HeaderSize..]));
    }

    [Test]
    public void Decode_WithAWrongPassword_LeavesNoFile()
    {
        Assert.That(Decode(Encode(CreateContent(100)), "wrong"), Is.False);
        Assert.That(File.Exists(FilePath("decoded")), Is.False);
    }

    // The magic number, version, work factor, both salts, key check, first and last content byte, and tags.
    [TestCase(0)]
    [TestCase(7)]
    [TestCase(11)]
    [TestCase(12)]
    [TestCase(28)]
    [TestCase(60)]
    [TestCase(HeaderSize)]
    [TestCase(HeaderSize + ChunkSize)]
    [TestCase(HeaderSize + StoredChunkSize)]
    [TestCase(-1)]
    public void ChangedFile_IsRejected(int position)
    {
        var stored = Encode(CreateContent(ChunkSize + 100));
        stored[position < 0 ? stored.Length + position : position] ^= 1;

        AssertRejected(stored);
    }

    [TestCase(int.MaxValue)]
    [TestCase(0)]
    [TestCase(-1)]
    public void UnreasonableWorkFactor_IsRejectedAtOnce(int iterations)
    {
        var stored = Encode(CreateContent(10));
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(stored.AsSpan(8), iterations);

        AssertRejected(stored);
    }

    // Empty, inside the header, header only, inside the first tag, and at and around the end of a chunk.
    [TestCase(0)]
    [TestCase(50)]
    [TestCase(HeaderSize)]
    [TestCase(HeaderSize + 5)]
    [TestCase(HeaderSize + StoredChunkSize - 1)]
    [TestCase(HeaderSize + StoredChunkSize)]
    [TestCase(HeaderSize + StoredChunkSize + 1)]
    [TestCase(HeaderSize + (2 * StoredChunkSize))]
    public void TruncatedFile_IsRejected(int length)
    {
        AssertRejected(Encode(CreateContent(3 * ChunkSize))[..length]);
    }

    [Test]
    public void ReorderedRepeatedOrAddedData_IsRejected()
    {
        var stored = Encode(CreateContent(3 * ChunkSize));
        var header = stored[..HeaderSize];
        var chunks = stored[HeaderSize..].Chunk(StoredChunkSize).ToArray();

        AssertRejected([.. header, .. chunks[1], .. chunks[0], .. chunks[2]]);
        AssertRejected([.. header, .. chunks[0], .. chunks[0], .. chunks[2]]);
        AssertRejected([.. header, .. chunks[0], .. chunks[2]]);
        AssertRejected([.. stored, .. chunks[2]]);
        AssertRejected([.. stored, 0]);
        AssertRejected([.. stored, .. new byte[TagSize]]);
    }

    [Test]
    public void ContentOfAnotherFile_IsRejected()
    {
        var first = Encode(CreateContent(100));
        var second = Encode(CreateContent(100));

        AssertRejected([.. first[..HeaderSize], .. second[HeaderSize..]]);
    }

    [Test]
    public void FileOfTheOldFormat_IsRejected()
    {
        File.WriteAllBytes(FilePath("source"), CreateContent(100));
        LegacyFormat.Encode(FilePath("source"), FilePath("old"), Password);

        AssertRejected(File.ReadAllBytes(FilePath("old")));
    }

    [Test]
    public void Encode_WithoutAccess_ThrowsAndKeepsTheTarget()
    {
        File.WriteAllText(FilePath("target"), "existing content");
        Assert.Throws<FileNotFoundException>(() => FileEncryption.Encode(FilePath("missing"), FilePath("target"), Key));

        File.WriteAllText(FilePath("source"), "content");
        using (new FileStream(FilePath("target"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Throws<IOException>(() => FileEncryption.Encode(FilePath("source"), FilePath("target"), Key));
        }

        Assert.That(File.ReadAllText(FilePath("target")), Is.EqualTo("existing content"));
        Assert.That(FileEncryption.Decode(FilePath("missing"), FilePath("target"), Password), Is.False);
        Assert.That(File.ReadAllText(FilePath("target")), Is.EqualTo("existing content"));
    }

    [Test]
    public void Verifier_AcceptsOnlyTheRightPassword()
    {
        var configuration = new FakeConfigurationManager { Compression = 1, EncryptPassMD5 = "old" };

        BackupPassword.EnableEncryption(configuration, Password);

        Assert.That((configuration.Encrypt, configuration.Compression, configuration.EncryptPassMD5), Is.EqualTo((1, 0, "")));
        Assert.That(configuration.EncryptPassVerifier, Does.StartWith("1$600000$").And.Not.Contain(Password));
        Assert.That(BackupPassword.IsCorrect(configuration, Password), Is.True);
        Assert.That(BackupPassword.IsCorrect(configuration, "wrong"), Is.False);
        Assert.That(BackupPassword.IsCorrect(configuration, ""), Is.False);
        Assert.That(BackupPassword.IsCorrect(configuration, null), Is.False);

        BackupPassword.DisableEncryption(configuration);

        Assert.That((configuration.Encrypt, configuration.EncryptPassVerifier), Is.EqualTo((0, "")));
        Assert.That(BackupPassword.IsCorrect(configuration, Password), Is.False);
    }

    /// <summary>
    /// The configuration can come from a medium. A damaged or cheaper verifier must not accept a password, and
    /// it must not fall back to an MD5 value.
    /// </summary>
    [TestCase("damaged")]
    [TestCase("1$600000$$")]
    [TestCase("2$600000$salt$check")]
    [TestCase(null)]
    public void UnusableVerifier_IsRejected(string verifier)
    {
        var weakKey = EncryptionKey.Derive(Password, new byte[16], 1000);
        var configuration = new FakeConfigurationManager
        {
            Encrypt = 1,
            EncryptPassVerifier = verifier ?? BackupPassword.CreateVerifier(weakKey),
            EncryptPassMD5 = Hash.GetMD5Hash(Password)
        };

        Assert.That(BackupPassword.IsCorrect(configuration, Password), Is.False);
    }

    private static byte[] CreateContent(int size)
    {
        var content = new byte[size];
        new Random(size).NextBytes(content);
        return content;
    }

    private void AssertRejected(byte[] stored)
    {
        Assert.That(Decode(stored), Is.False);
        Assert.That(File.Exists(FilePath("decoded")), Is.False);
    }

    private byte[] Encode(byte[] content)
    {
        File.WriteAllBytes(FilePath("source"), content);
        FileEncryption.Encode(FilePath("source"), FilePath("encoded"), Key);
        return File.ReadAllBytes(FilePath("encoded"));
    }

    private bool Decode(byte[] stored, string password = Password)
    {
        File.WriteAllBytes(FilePath("stored"), stored);
        return FileEncryption.Decode(FilePath("stored"), FilePath("decoded"), password);
    }

    private string FilePath(string name) => Path.Combine(directory, name);
}
