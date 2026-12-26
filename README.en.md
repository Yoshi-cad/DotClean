[![License: MIT](https://img.shields.io/badge/License-MIT-2e7d32)](LICENSE)
[![Third-party libraries: none](https://img.shields.io/badge/Third--party_libraries-none-1565c0)](build.cmd)

<p align="center"><img src="docs/icon.png" width="160" alt="Icon: a retro Mac-style computer in a trash can"></p>

# DotClean

[日本語](README.md) | English

A small Windows app that removes, in one go, the many `._xxxx` files that show up when you bring folders from a Mac to Windows.

![Scan results](docs/main.png)

> The app's interface is in Japanese only. The tables below give the English meaning of each label.

## What are "._" files?

When macOS copies files to places such as USB drives and shared folders, it creates these files to hold extra information like tags and custom icons. `photo.jpg` gets a companion named `._photo.jpg`. Windows does not use them, so deleting them normally leaves the contents of the original files untouched.

The extra information itself is lost, however, so take care with folders you plan to use on a Mac again.

## Download

1. Get `DotClean-<version>-x64.zip` from [Releases](https://github.com/Yoshi-cad/DotClean/releases/latest).
2. Right-click the zip, choose **Extract All**, and extract it anywhere you like. No installation is needed.

The app is not signed, so Windows may show "Windows protected your PC" the first time you run it. If so, click **More info**, then **Run anyway**.

## How to use

1. Run `DotClean.exe`.
2. Drop a folder onto the window, or pick one with **フォルダーを選択...** (Select folder). You can also drop a folder onto the `DotClean.exe` icon.
3. The app searches all subfolders and lists what it finds. Nothing is deleted at this point.
4. Click **○ 件を削除** (Delete N files), then click **OK** in the confirmation dialog.

![Confirmation dialog](docs/confirm.png)

*The dialog reads: "15 files will be moved to the Recycle Bin. Continue?" The right-hand button is Cancel.*

### Working with the list

| Action | Result |
| --- | --- |
| Click a checkbox in the **削除** (Delete) column | Include or exclude that file |
| Click the **削除** column header | Toggle all files |
| Select rows and press Space | Toggle the selected rows |

The columns are, from left to right: Delete, File name, Folder, Size and Type.

### Options and buttons

| Label | Default | Meaning |
| --- | --- | --- |
| .DS_Store も対象にする | Off | Also look for `.DS_Store`, the Finder's view settings file |
| ごみ箱へ移動する | On | Move files to the Recycle Bin. When off, files are deleted permanently, which is faster for large numbers of files |
| 中止 | – | Stop the current scan or deletion |

## Safeguards

- The app checks file contents as well as names. Only files confirmed to be macOS metadata (AppleDouble format) are selected at first. Their type is shown as **macOS の付属情報** (macOS metadata).
- Files whose names start with `._` but whose contents are something else are marked **要確認** (Needs checking) and left unselected.
- Folders whose names start with `._` are never deleted.
- Symbolic links and junctions are not followed.

## Notes

- Files in places without a Recycle Bin, such as USB drives and network folders, are deleted permanently. The confirmation dialog warns you when this applies.
- Files with paths of 260 characters or more cannot go to the Recycle Bin. Turn off **ごみ箱へ移動する** to delete them.

## Requirements

- 64-bit Windows (tested on Windows 11)
- .NET Framework 4.x (included with Windows 10 and 11)

## Building

The build uses the C# compiler that comes with Windows, so no development tools are needed. Get the source and double-click `build.cmd` to create `DotClean.exe` in the same folder.

```bat
build.cmd
```

To redraw the icon, install Python and Pillow, then run this before building:

```bat
python tools\make_icon.py
```

## License

Released under the [MIT License](LICENSE). No third-party libraries or assets are included.
