// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Brightbits.BSH.Engine.Security;
using BSH.Test.Helpers;
using NUnit.Framework;

namespace BSH.Test.Security;

/// <summary>
/// The fixed values were written by the encryption code of schema 12. They must never change.
/// </summary>
[Category("Smoke")]
public class LegacyEncryptionTests
{
    private const string Password = "legacy-backup-password";

    private string directory;

    [SetUp]
    public void SetUp() => directory = Directory.CreateTempSubdirectory("bsh-legacy-encryption-").FullName;

    [TearDown]
    public void TearDown() => TempDirectory.DeleteBestEffort(directory);

    [TestCase(0, "qL9f5uJLM7yrHlE5iSzYWQ==")]
    [TestCase(1, "KZJjuTsPnVZLfWeR+2Hnig==")]
    [TestCase(15, "XdQFgI/0Fsp2aWp784w8xw==")]
    [TestCase(16, "JSYSuvGFXbsC3DSwpypjEQCIxogO7pOINF5/i2HKyWQ=")]
    [TestCase(17, "JSYSuvGFXbsC3DSwpypjEc/8d5iko/VehkqjXrMkJv0=")]
    public void Decode_ReadsFilesOfOlderReleases(int size, string stored)
    {
        var content = Enumerable.Range(0, size).Select(i => (byte)((i * 7) + 3)).ToArray();
        AssertDecodes(Convert.FromBase64String(stored), content);
        Assert.That(Convert.ToBase64String(Encode(content)), Is.EqualTo(stored), "The test helper must write the original format.");
    }

    [Test]
    public void Decode_ReadsATextFileOfOlderReleases()
    {
        AssertDecodes(
            Convert.FromBase64String("L4ILzb3MG8Paf1NSBmdDKgWEK6CT7nstV4P2A9QFgZLN0iYPYS70tT5OwuUGT0ZoKJzx075DM1WYrg+b87VIig=="),
            Encoding.UTF8.GetBytes("BSH3 legacy encrypted backup compatibility vector"));
    }

    [Test]
    public void Decode_ReadsALargeFileOfOlderReleases()
    {
        var content = Enumerable.Range(0, 200_000).Select(i => (byte)((i * 7) + 3)).ToArray();
        var stored = Encode(content);

        Assert.That(Convert.ToHexString(SHA256.HashData(stored)), Is.EqualTo("82C2B6F2CDFC4C6EFCEFD308614D89337A18D76AE37D1446353CA38BD8D5A78D"));
        AssertDecodes(stored, content);
    }

    [Test]
    public void Decode_WithAWrongPassword_LeavesNoFile()
    {
        var stored = FilePath("stored");
        File.WriteAllBytes(stored, Encode("some content"u8.ToArray()));

        Assert.That(LegacyEncryption.Decode(stored, FilePath("decoded"), "wrong"), Is.False);

        Assert.That(File.Exists(FilePath("decoded")), Is.False);
    }

    [Test]
    public void Decode_WithoutASource_KeepsTheTarget()
    {
        File.WriteAllText(FilePath("decoded"), "existing content");

        Assert.That(LegacyEncryption.Decode(FilePath("missing"), FilePath("decoded"), Password), Is.False);

        Assert.That(File.ReadAllText(FilePath("decoded")), Is.EqualTo("existing content"));
    }

    private void AssertDecodes(byte[] stored, byte[] content)
    {
        File.WriteAllBytes(FilePath("stored"), stored);
        Assert.That(LegacyEncryption.Decode(FilePath("stored"), FilePath("decoded"), Password), Is.True);
        Assert.That(File.ReadAllBytes(FilePath("decoded")).AsSpan().SequenceEqual(content), Is.True);
    }

    private byte[] Encode(byte[] content)
    {
        File.WriteAllBytes(FilePath("source"), content);
        LegacyFormat.Encode(FilePath("source"), FilePath("encoded"), Password);
        return File.ReadAllBytes(FilePath("encoded"));
    }

    private string FilePath(string name) => Path.Combine(directory, name);
}
