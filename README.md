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

### Run the engine tests on Linux and macOS

Run from `src`:

```sh
dotnet test BSH.Engine.Test
```

This gives quick feedback on engine changes, but it does not replace the tests on Windows. The apps need Windows, and the engine uses another SQLite version there.

`BSH.Engine.Test` compiles the engine tests of `BSH.Test`, including new ones. It leaves out every file that imports a namespace of the apps, so keep engine tests in files of their own. Wrap Windows paths in `TestPath.Native`, and mark a test that needs Windows with `[Platform("Win")]`.

## Support and Help

* **Questions and Improvements**: Please use the community [support forum](https://forum.brightbits.de/) (in german) or the disucssion tab for reaching out.
* **Issues and Errors**: You can use the issue tracker to report software bugs, issues, and enhancements.
