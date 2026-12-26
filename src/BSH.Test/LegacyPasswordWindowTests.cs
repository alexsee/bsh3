// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Brightbits.BSH.Engine.Security;
using Brightbits.BSH.Main;
using NUnit.Framework;

namespace BSH.Test;

[Apartment(ApartmentState.STA)]
public class LegacyPasswordWindowTests
{
    private const uint WmChar = 0x0102;

    [Test]
    public void TypedPasswordKeepsQuotationMarksAndApostrophes()
    {
        using var window = new frmPassword();

        Type(window.txtPassword, "ab\"cd'ef");

        Assert.That(window.txtPassword.Text, Is.EqualTo("ab\"cd'ef"));
    }

    [TestCase("ab\"cd", "cdab")]
    [TestCase("ab\"cd'ef", "efcdab")]
    [TestCase("secret'", "secret")]
    public void PasswordTypedIntoOlderReleasesIsACandidate(string typed, string stored)
    {
        using var window = new Form();
        using var textBox = CreateTextBoxOfOlderReleases();
        window.Controls.Add(textBox);

        Type(textBox, typed);

        Assert.That(textBox.Text, Is.EqualTo(stored));
        Assert.That(LegacyPasswords.GetCandidates(typed), Does.Contain(stored));
    }

    [Test]
    public void PasswordPastedIntoOlderReleasesIsACandidate()
    {
        using var window = new Form();
        using var textBox = CreateTextBoxOfOlderReleases();
        window.Controls.Add(textBox);
        _ = textBox.Handle;

        textBox.SelectedText = "ab\"cd'ef";

        Assert.That(textBox.Text, Is.EqualTo("abcdef"));
        Assert.That(LegacyPasswords.GetCandidates("ab\"cd'ef"), Does.Contain("abcdef"));
    }

    private static TextBox CreateTextBoxOfOlderReleases()
    {
        var textBox = new TextBox { UseSystemPasswordChar = true };
        textBox.TextChanged += (_, _) =>
        {
            textBox.Text = textBox.Text.Replace("\"", "");
            textBox.Text = textBox.Text.Replace("'", "");
        };
        return textBox;
    }

    private static void Type(TextBox textBox, string text)
    {
        foreach (var character in text)
        {
            SendMessage(textBox.Handle, WmChar, character, 0);
        }
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll", EntryPoint = "SendMessageW", ExactSpelling = true)]
    private static extern IntPtr SendMessage(IntPtr window, uint message, nint wParam, nint lParam);
}
