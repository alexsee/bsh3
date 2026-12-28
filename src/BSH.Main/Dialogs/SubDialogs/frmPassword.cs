// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Drawing;
using System.Windows.Forms;
using Resources = BSH.Main.Properties.Resources;

namespace Brightbits.BSH.Main;

public partial class frmPassword
{
    private readonly TextBox txtRepeat;
    private readonly Label lblMismatch;

    public frmPassword()
        : this(isNewPassword: false)
    {
    }

    /// <param name="isNewPassword">
    /// Asks twice for a password that is not set yet, because nothing can tell later that it was mistyped.
    /// </param>
    public frmPassword(bool isNewPassword)
    {
        InitializeComponent();

        if (!isNewPassword)
        {
            return;
        }

        Text = "Backup Service Home - " + Resources.DLG_NEW_PASSWORD_TITLE;
        Label2.Text = Resources.DLG_NEW_PASSWORD_TITLE;
        Label3.Text = Resources.DLG_NEW_PASSWORD_TEXT;
        Button1.Text = Resources.DLG_NEW_PASSWORD_OK;

        // The window that asks for an existing password offers to save it.
        chkSavePwd.Visible = false;

        var gap = txtPassword.Height / 6;
        var labelOffset = Label4.Top - txtPassword.Top;
        txtPassword.Top = Label3.Bottom + gap;
        Label4.Top = txtPassword.Top + labelOffset;

        txtRepeat = new TextBox
        {
            Name = "txtRepeat",
            UseSystemPasswordChar = true,
            Bounds = new Rectangle(txtPassword.Left, txtPassword.Bottom + gap, txtPassword.Width, txtPassword.Height),
            Anchor = txtPassword.Anchor,
            TabIndex = txtPassword.TabIndex + 1
        };
        var lblRepeat = new Label { Name = "lblRepeat", AutoSize = true, Text = Resources.DLG_NEW_PASSWORD_REPEAT };
        lblMismatch = new Label
        {
            Name = "lblMismatch",
            AutoSize = true,
            ForeColor = Color.Firebrick,
            Text = Resources.DLG_NEW_PASSWORD_MISMATCH_TEXT,
            Visible = false
        };
        Controls.AddRange([txtRepeat, lblRepeat, lblMismatch]);
        lblRepeat.Location = new Point(Label4.Right - lblRepeat.PreferredWidth, txtRepeat.Top + labelOffset);
        lblMismatch.Location = new Point(txtRepeat.Right - lblMismatch.PreferredWidth, txtRepeat.Bottom + gap);

        Button1.Enabled = false;
        Button1.Click += ConfirmNewPassword;
        txtPassword.TextChanged += NewPasswordChanged;
        txtRepeat.TextChanged += NewPasswordChanged;
        txtRepeat.KeyDown += txtPassword_KeyDown;
    }

    private void NewPasswordChanged(object sender, EventArgs e)
    {
        Button1.Enabled = txtPassword.TextLength > 0;
        lblMismatch.Visible = false;
    }

    private void ConfirmNewPassword(object sender, EventArgs e)
    {
        if (txtPassword.Text == txtRepeat.Text)
        {
            return;
        }

        // keeps the window open
        DialogResult = DialogResult.None;
        lblMismatch.Visible = true;
        txtRepeat.Focus();
    }

    private void txtPassword_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.KeyCode != Keys.Enter)
        {
            return;
        }

        if (txtRepeat != null && sender == txtPassword && txtRepeat.TextLength == 0)
        {
            txtRepeat.Focus();
            return;
        }

        Button1.PerformClick();
    }
}
