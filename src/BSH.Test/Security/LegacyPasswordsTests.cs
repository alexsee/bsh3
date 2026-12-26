// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using Brightbits.BSH.Engine.Security;
using NUnit.Framework;

namespace BSH.Test.Security;

public class LegacyPasswordsTests
{
    [TestCase("secret", new[] { "secret" })]
    [TestCase("ab\"cd", new[] { "ab\"cd", "abcd", "cdab" })]
    [TestCase("a'b\"c", new[] { "a'b\"c", "abc", "cba" })]
    [TestCase("'secret'", new[] { "'secret'", "secret" })]
    [TestCase("\"'", new[] { "\"'" })]
    [TestCase("", new string[0])]
    [TestCase(null, new string[0])]
    public void GetCandidates_ReturnsTheEnteredPasswordBeforeItsLegacyForms(string password, string[] expected)
    {
        Assert.That(LegacyPasswords.GetCandidates(password), Is.EqualTo(expected));
    }
}
