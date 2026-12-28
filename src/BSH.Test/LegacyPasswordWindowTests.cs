// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Drawing;
using System.Globalization;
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

    [Test]
    public void NewPasswordMustNotBeEmpty()
    {
        using var window = new frmPassword(isNewPassword: true);
        window.Show();

        Assert.That(window.Button1.Enabled, Is.False);

        window.txtPassword.Text = "secret";

        Assert.That(window.Button1.Enabled, Is.True);
    }

    [TestCase("secret", DialogResult.OK, false)]
    [TestCase("secrte", DialogResult.None, true)]
    [TestCase("", DialogResult.None, true)]
    public void NewPasswordMustBeRepeated(string repeated, DialogResult expectedResult, bool mismatchShown)
    {
        using var window = new frmPassword(isNewPassword: true);
        window.Show();

        window.txtPassword.Text = "secret";
        window.Controls["txtRepeat"].Text = repeated;
        window.Button1.PerformClick();

        Assert.That(window.DialogResult, Is.EqualTo(expectedResult));
        Assert.That(window.Controls["lblMismatch"].Visible, Is.EqualTo(mismatchShown));
    }

    [TestCase("de")]
    [TestCase("en")]
    public void NewPasswordWindowShowsItsTextsCompletely(string language)
    {
        var previousCulture = Thread.CurrentThread.CurrentUICulture;
        try
        {
            Thread.CurrentThread.CurrentUICulture = CultureInfo.GetCultureInfo(language);
            using var window = new frmPassword(isNewPassword: true);
            window.Show();
            window.txtPassword.Text = "secret";
            window.Button1.PerformClick();

            var mismatch = window.Controls["lblMismatch"];
            var repeat = window.Controls["lblRepeat"];
            Assert.That(mismatch.Bottom, Is.LessThanOrEqualTo(window.Panel1.Top));
            Assert.That(mismatch.Left, Is.GreaterThanOrEqualTo(0));
            Assert.That(repeat.Left, Is.GreaterThanOrEqualTo(0));
            Assert.That(repeat.Right, Is.LessThanOrEqualTo(window.txtPassword.Left));
            var text = window.Label3.GetPreferredSize(new Size(window.Label3.Width, 0));
            Assert.That(text.Height, Is.LessThanOrEqualTo(window.Label3.Height));
        }
        finally
        {
            Thread.CurrentThread.CurrentUICulture = previousCulture;
        }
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
