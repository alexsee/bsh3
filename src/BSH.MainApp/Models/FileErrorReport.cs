// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Globalization;
using System.Text;
using Brightbits.BSH.Engine;
using Brightbits.BSH.Engine.Models;
using BSH.MainApp.Helpers;

namespace BSH.MainApp.Models;

/// <summary>
/// The content of the file error dialog: what happened, and the affected files grouped by reason.
/// </summary>
public sealed class FileErrorReport
{
    public FileErrorReport(ActionType action, IReadOnlyCollection<FileErrorItem> items, int totalFileCount = 0)
    {
        // Without a single failed file, the text about files would be wrong.
        var key = items.Any(item => !item.IsWholeOperation) ? GetFileTextKey(action) : null;
        Title = (key == null ? GetTitleKey(action) : key + "_Title").GetLocalizedOrKey();
        Explanation = key == null ? "" : (key + "_Text").GetLocalizedOrKey();
        Groups = FileErrorGroup.Create(items);

        var hidden = totalFileCount - items.Count;
        Footer = hidden > 0
            ? string.Format(CultureInfo.CurrentCulture, "Overview_FailedFiles_More".GetLocalizedOrKey(), hidden)
            : "";
    }

    public string Title { get; }

    public string Explanation { get; }

    public IReadOnlyList<FileErrorGroup> Groups { get; }

    public string Footer { get; }

    /// <summary>
    /// Returns the report as text for the clipboard, including the original message of every error.
    /// </summary>
    public string ToText()
    {
        var text = new StringBuilder();
        text.AppendLine(Title);
        foreach (var group in Groups)
        {
            text.AppendLine().AppendLine(group.Title);
            foreach (var item in group)
            {
                text.AppendLine(string.Join(" - ", new[] { item.Path, item.Problem }.Where(part => !string.IsNullOrWhiteSpace(part))));
            }
        }

        if (Footer.Length > 0)
        {
            text.AppendLine().AppendLine(Footer);
        }

        return text.ToString();
    }

    internal static string GetTitleKey(ActionType action) => action switch
    {
        ActionType.Backup => "Status_Errors_Backup_Title",
        ActionType.Restore => "Status_Errors_Restore_Title",
        ActionType.Delete => "Status_Errors_Delete_Title",
        ActionType.Modify => "Status_Errors_Modify_Title",
        _ => "Status_Errors_Other_Title"
    };

    /// <summary>
    /// Returns the start of the keys for the title and the explanation of failed files.
    /// </summary>
    internal static string? GetFileTextKey(ActionType action) => action switch
    {
        ActionType.Backup => "Status_FailedFiles_Backup",
        ActionType.Restore => "Status_FailedFiles_Restore",
        ActionType.Delete => "Status_FailedFiles_Delete",
        ActionType.Modify => "Status_FailedFiles_Modify",
        _ => null
    };
}
