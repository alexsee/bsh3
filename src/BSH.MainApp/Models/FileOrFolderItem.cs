// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.ComponentModel;
using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml.Media.Imaging;

namespace BSH.MainApp.Models;

public class FileOrFolderItem : INotifyPropertyChanged
{
    public string Name
    {
        get; set;
    } = string.Empty;

    public string DisplayName
    {
        get; set;
    } = string.Empty;

    public string FullPath
    {
        get; set;
    } = string.Empty;

    public DateTime FileDateModified
    {
        get; set;
    }

    public DateTime FileDateCreated
    {
        get; set;
    }

    public double FileSize
    {
        get; set;
    }

    public bool IsFile
    {
        get; set;
    }

    /// <summary>
    /// True when the listed backup stored a new or modified copy of this file. Not set for folders;
    /// the browser content service resolves folder changes while highlighting is on.
    /// </summary>
    public bool IsChangedInBackup
    {
        get; set;
    }

    /// <summary>
    /// True when "highlight changes in this backup" is on and this item was not changed in the backup.
    /// </summary>
    public bool IsDimmed
    {
        get;
        set
        {
            if (field == value)
            {
                return;
            }

            field = value;
            OnPropertyChanged();
        }
    }

    public BitmapSource? Icon16
    {
        get;
        set => SetIcon(ref field, value);
    }

    public BitmapSource? Icon64
    {
        get;
        set => SetIcon(ref field, value);
    }

    private void SetIcon(ref BitmapSource? icon, BitmapSource? value, [CallerMemberName] string? propertyName = null)
    {
        if (ReferenceEquals(icon, value))
        {
            return;
        }

        icon = value;
        OnPropertyChanged(propertyName);
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    protected virtual void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
