// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.ComponentModel;
using System.IO;
using System.Security.Cryptography;
using Brightbits.BSH.Engine.Security;
using Brightbits.BSH.Engine.Services;
using NUnit.Framework;

namespace BSH.Test;

public class UncTargetProbeTests
{
    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    [TestCase(@"C:\Backups")]
    [TestCase(@"\")]
    public void Probe_ReturnsInvalidPathForNonUnc(string? path)
    {
        var result = UncTargetProbe.Probe(path, null, null, requireEmptyTarget: false);

        Assert.That(result.Status, Is.EqualTo(UncProbeStatus.InvalidPath));
    }

    [Test]
    public void Probe_NormalizesForwardSlashesBeforeValidation()
    {
        var result = UncTargetProbe.Probe("//server/share", null, null, requireEmptyTarget: false);

        Assert.That(result.NormalizedPath, Is.EqualTo(@"\\server\share"));
        Assert.That(result.Status, Is.Not.EqualTo(UncProbeStatus.InvalidPath));
    }

    [Test]
    [Platform("Win")]
    public void NetworkConnection_PlaintextPassword_IsUsedWhenPasswordIsEncryptedFalse()
    {
        const string plaintext = "ShareSecret!42";
        Assert.That(
            Crypto.DecryptString(plaintext, DataProtectionScope.LocalMachine),
            Is.EqualTo(""),
            "Plaintext must not round-trip through DecryptString (default NetworkConnection path).");

        var encrypted = Crypto.EncryptString(plaintext, DataProtectionScope.LocalMachine);
        Assert.That(
            Crypto.DecryptString(encrypted, DataProtectionScope.LocalMachine),
            Is.EqualTo(plaintext));

        Assert.Throws<Win32Exception>(() =>
        {
            using var _ = new NetworkConnection(
                @"\\invalid-host-that-does-not-exist-bsh3\share",
                "user",
                plaintext,
                passwordIsEncrypted: false);
        });

        using var mistypedConnection = new NetworkConnection(
            @"\\invalid-host-that-does-not-exist-bsh3\share",
            "user",
            plaintext);
        Assert.That(mistypedConnection.RemoteShare, Is.Null);
    }

    [Test]
    public void NetworkConnectionSkipsHostWithoutShare()
    {
        using var connection = new NetworkConnection(@"\\host", "user", "password", passwordIsEncrypted: false);

        Assert.That(connection.RemoteShare, Is.Null);
    }
}
