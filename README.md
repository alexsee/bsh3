<p>
  <h1 align="center">
    <img width="520" alt="Screenshot_20221022_104343" src="https://user-images.githubusercontent.com/519157/202853502-1b681971-b899-4446-95c7-70e88b49a3d3.png">
    <br>Backup Service Home
  </h1>
  <p align="center">
    Backup Service Home 3 is a free, simple to use, and open source file backup software.
    <br />
    <a href="#about">About</a>
    ·
    <a href="https://www.brightbits.de/en/products/backup-service-home/download/">Download</a>
    ·
    <a href="https://docs.brightbits.de/bsh/">Documentation</a>
    ·
    <a href="#contribute">Developing</a>
  </p>
</p>

## About

Backup Service Home 3 is a free, simple to use, and open source file backup software for Windows based on SDK-style .NET (`net10.0-windows`) and written in C#.
It will let you back up your important files on your computer without having to know technical jargon.
Whether it's pictures, documents, music or videos.
With the built-in backup browser, restoring your files is a breeze.
File preview, search and scheduler.

For more details, see [About Backup Service Home](https://www.brightbits.de/en/products/backup-service-home/overview/).

## Download

See the [download page](https://www.brightbits.de/en/products/backup-service-home/download/) on the Backup Service Home website.

## Documentation

See the [documentation](https://docs.brightbits.de/bsh/) on the Backup Service Home website.

## Contribute

You can help make Backup Service Home better by

* Star the project here on Github, and share it with your friends
* Download the official build from https://www.brightbits.de
* Help to improve the code by taking some of the *help wanted* issues

### Run the smoke tests

Run from `src` on Windows with the project's .NET SDK and Windows App Runtime installed. CI uses the [runtime setup script](tools/Install-WindowsAppRuntime.ps1) after NuGet restore to install the version pinned in the lock file.

```powershell
dotnet test BSH.Test/BSH.Test.csproj -p:Platform=x64 --filter "TestCategory=Smoke"
```

After a current Debug x64 build, add `--no-build --no-restore` for a quick rerun. The smoke tests cover local backup and restore, restore failure safety, legacy incremental backups, delete cancellation, backup size, and backup location status. They use temporary files and simulated storage or media where needed.

### Try the engine on Linux and macOS (experimental)

The apps need Windows. The engine also runs on Linux and macOS, with a small command line program. Run from `src`:

```sh
dotnet test BSH.Engine.Test
dotnet build BSH.Cli
alias bsh="$PWD/BSH.Cli/bin/Debug/net10.0/bsh"

bsh init --source ~/Documents ~/Pictures --target /Volumes/Backup/bsh
bsh backup
bsh list
bsh files 1 /Documents
bsh restore 1 /Documents/Letters --to ~/Restored
```

`--compress` or `--encrypt` belong to `init`. The password comes from the environment variable `BSH_PASSWORD`. Use `--data` to keep the settings and the database of a test in a separate folder.

* A backup can only be used on the kind of system that made it. Windows stores paths with `\`, the others with `/`.
* Only folders are possible as target, for example a mounted drive. FTP is missing.
* Symbolic links are skipped. Owners, access control lists, and extended attributes are not stored. Encrypted files also lose their permissions.
* Files that change during the backup are not protected by a snapshot.

`BSH.Engine.Test` compiles the engine tests of `BSH.Test`. Add new engine tests to its project file, and wrap Windows paths in `TestPath.Native`.

## Support and Help

* **Questions and Improvements**: Please use the community [support forum](https://forum.brightbits.de/) (in german) or the disucssion tab for reaching out.
* **Issues and Errors**: You can use the issue tracker to report software bugs, issues, and enhancements.
