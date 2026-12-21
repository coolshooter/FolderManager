# Folder Manager

Folder Manager is a file manager for Windows, built with WPF.
It helps you organize files and folders, group them into categories, create convenient links
to them, track frequently used items, and navigate to those items.

## Download and run

1. Download `FolderManager-win-x64.zip` from the [latest release](https://github.com/coolshooter/FolderManager/releases/latest).
2. Extract the archive.
3. Run `FolderManager.Wpf.exe`.

No installation or separate .NET runtime is required.

## Run from source

Install the .NET 10 SDK, then run the following command from the repository root:

```powershell
dotnet run --project FolderManager.Wpf
```

## Storage

The app stores preferences (`settings.json`) and workspace data, including categories, links,
and usage totals (`workspace.db`), under `%LOCALAPPDATA%\FolderManager`.

