// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using Brightbits.BSH.Engine.Models;
using BSH.MainApp.Models;

namespace BSH.MainApp.Contracts.Services;

public interface IBrowserDialogService
{
    Task<IReadOnlyList<string>> ShowDeleteBackupsWindowAsync(IReadOnlyList<VersionDetails> versions);

    Task<IReadOnlyList<DeleteContentTarget>> ShowDeleteSelectedContentWindowAsync(
        IReadOnlyList<(DeleteContentTarget Target, IReadOnlyList<VersionDetails> Versions)> candidates);

    Task<string?> ShowRenameFavoriteWindowAsync(BrowserFavoriteItem favorite);

    Task<string?> PickRestoreDestinationFolderAsync();
}
