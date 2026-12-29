// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using CommandLine;

namespace Brightbits.BSH.Cli;

public abstract class CommonOptions
{
    [Option("data", HelpText = "Folder for the settings, the backup database, and the log. Default: the application data folder of the user.")]
    public string? DataFolder { get; set; }
}

[Verb("init", HelpText = "Choose what to back up and where to.")]
public class InitOptions : CommonOptions
{
    [Option("source", Required = true, HelpText = "Folders to back up.")]
    public IEnumerable<string> Sources { get; set; } = [];

    [Option("target", Required = true, HelpText = "Folder for the backups. Its parent folder must exist.")]
    public string Target { get; set; } = "";

    [Option("exclude", HelpText = "Folders or files inside the sources to skip.")]
    public IEnumerable<string> Excludes { get; set; } = [];

    [Option("compress", SetName = "compress", HelpText = "Compress the stored files.")]
    public bool Compress { get; set; }

    [Option("encrypt", SetName = "encrypt", HelpText = "Encrypt the stored files with the password from " + Commands.PasswordVariable + ".")]
    public bool Encrypt { get; set; }
}

[Verb("backup", HelpText = "Back up new and changed files.")]
public class BackupOptions : CommonOptions
{
    [Option("full", HelpText = "Store all files again.")]
    public bool Full { get; set; }

    [Option("title", Default = "", HelpText = "Title of the backup.")]
    public string Title { get; set; } = "";
}

[Verb("list", HelpText = "List the backups.")]
public class ListOptions : CommonOptions
{
}

[Verb("files", HelpText = "List the files of a backup.")]
public class FilesOptions : CommonOptions
{
    [Value(0, MetaName = "backup", Required = true, HelpText = "Number from the list command.")]
    public int Version { get; set; }

    [Value(1, MetaName = "folder", HelpText = "Stored folder, for example /Documents/Letters.")]
    public string? Folder { get; set; }
}

[Verb("restore", HelpText = "Restore a backup, a folder, or a file.")]
public class RestoreOptions : CommonOptions
{
    [Value(0, MetaName = "backup", Required = true, HelpText = "Number from the list command.")]
    public int Version { get; set; }

    [Value(1, MetaName = "path", HelpText = "Stored folder or file, for example /Documents/Letters. Default: everything.")]
    public string? Path { get; set; }

    [Option("to", HelpText = "Restore into this folder, below the name of the source. Default: the original location.")]
    public string? Destination { get; set; }

    [Option("overwrite", HelpText = "Replace existing files. Without it they are kept.")]
    public bool Overwrite { get; set; }
}
