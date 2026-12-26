// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using Brightbits.BSH.Engine.Exceptions;
using Brightbits.BSH.Engine.Models;
using NUnit.Framework;

namespace BSH.Test;

public class FileErrorClassifierTests
{
    [TestCase(32, FileErrorReason.InUse)]
    [TestCase(33, FileErrorReason.InUse)]
    [TestCase(5, FileErrorReason.AccessDenied)]
    [TestCase(3, FileErrorReason.NotFound)]
    [TestCase(206, FileErrorReason.PathTooLong)]
    [TestCase(112, FileErrorReason.DiskFull)]
    [TestCase(64, FileErrorReason.DeviceUnavailable)]
    [TestCase(1117, FileErrorReason.Other)]
    public void Classify_UsesTheWindowsErrorCode(int errorCode, FileErrorReason expected)
    {
        var exception = new IOException("error", unchecked((int)0x80070000) | errorCode);

        Assert.That(FileErrorClassifier.Classify(new FileNotProcessedException(exception)), Is.EqualTo(expected));
    }

    private static IEnumerable<TestCaseData> TypedExceptions()
    {
        yield return new TestCaseData(new UnauthorizedAccessException(), FileErrorReason.AccessDenied);
        yield return new TestCaseData(new FileNotFoundException(), FileErrorReason.NotFound);
        yield return new TestCaseData(new DirectoryNotFoundException(), FileErrorReason.NotFound);
        yield return new TestCaseData(new PathTooLongException(), FileErrorReason.PathTooLong);
        yield return new TestCaseData(new DeviceNotReadyException(), FileErrorReason.DeviceUnavailable);
        yield return new TestCaseData(new IOException("no Windows error"), FileErrorReason.Other);
        yield return new TestCaseData(new FileNotProcessedException(), FileErrorReason.Other);
        yield return new TestCaseData(null, FileErrorReason.Other);
    }

    [TestCaseSource(nameof(TypedExceptions))]
    public void Classify_UsesTheExceptionType(Exception exception, FileErrorReason expected)
    {
        Assert.That(FileErrorClassifier.Classify(exception), Is.EqualTo(expected));
    }

    [Test]
    public void Classify_LooksThroughWrappingExceptions()
    {
        // Failed deletions wrap the cause in an IOException without an error code.
        var exception = new FileNotProcessedException(new IOException("not deleted", new UnauthorizedAccessException()));

        Assert.That(FileErrorClassifier.Classify(exception), Is.EqualTo(FileErrorReason.AccessDenied));
    }
}
