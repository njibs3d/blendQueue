# blendQueue

A minimalist Windows desktop app for drag-and-drop batch & queue rendering of `.blend` files through Blender's command-line renderer — no manual `cmd.exe` setup required.

DISCLAIMER  : This program is fully vibecoded 

![blendQueue render queue with frame range and per-file Blender version controls](docs/screenshots/render-queue.png)

## Download (Windows)

Grab the standalone single-file **`blendQueue.exe`** (`17.8 MB`, no `.NET` install required) from the [Latest Release](https://github.com/njibs3d/blendQueue/releases/latest).

## Drag & Drop Workflow

Drop individual `.blend` files or entire folders anywhere onto the window (or directly onto `blendQueue.exe`), optionally adjust frame ranges, override render output, or assign a specific Blender version per file, and press **`▶ RENDER!!!`**.

![blendQueue drag and drop welcome screen](docs/screenshots/drop-zone.png)

## Features

- **Drag & Drop** `.blend` files or entire folders anywhere onto the window (or directly onto `blendQueue.exe`). Automatically ignores `.blend1`/`.blend2` backups.
- **Multi-Version Blender Support**: Auto-detects installed Blender versions (`Program Files`, `LocalAppData`, `Steam`, `WinGet`, `PATH`) and lets you **`+ Add`** & save multiple custom `blender.exe` versions with real version detection.
- **Per-File Blender Version**: Assign a specific Blender version to individual `.blend` files in the same render queue.
- **Flexible Frame Ranges**: Render the full `.blend` animation (`-a`), a bounded or open-ended **Frame Range** (`-s`, `-e`, `-j`), or custom frames (`-f 1,10,25` / `1..15`).
- **Override Render Output**: Toggle per-file (or **Apply to All**) overrides for output folder (`-o`), `{name}_####` filename pattern with optional per-file subfolder, format (`PNG`, `MP4 Video (H.264)`, `OpenEXR`, `JPEG`, `TIFF`, `WebP`, etc.), resolution presets & custom `W × H` / `Scale %`, samples, skip existing frames, and transparent background.
- **Clean Windows Terminal `.bat` Execution**: Writes a minimal `.bat` file containing only your exact `"blender.exe" -b "file.blend" ...` commands and launches it directly in Windows Terminal / `cmd.exe`, freezing `blendQueue` cleanly until rendering finishes (zero UI memory overhead or crashes on heavy scenes).
- **Blender Add-on (4.5 LTS / 5.0+)**: Send the active `.blend` file directly from Blender's **Render** menu, **Output Properties**, or **3D Viewport Sidebar** straight into `blendQueue` — automatically launching `blendQueue` if it isn't open, or appending to the running queue if it is.
- **Overnight Controls**: Engine (`-E`), Cycles GPU device (`--cycles-device`), scene (`-S`), extra CLI flags, **Save/Load Queue** (`.json`), **Export `.bat`**, **Continue on error**, and post-queue actions (`Beep`, `Open Output Folder`, `Sleep`, `Shutdown`).

## Blender Add-on (Blender 4.5+ / 5.0+)

`blendQueue` ships as a standard Blender **Extension** (`blender-addon/blendqueue`) compatible with **Blender 4.5 LTS**, **Blender 5.0**, **5.1**, **5.2 LTS**, and newer versions (no upper version cap, pure Python stdlib).

### Install

1. Download **`blendqueue-blender-addon-v1.0.0.zip`** from the [Latest Release](https://github.com/njibs3d/blendQueue/releases/latest) (or package it locally with `python3 blender-addon/package_addon.py`).

2. In Blender (**4.5+** or **5.0+**), go to **Edit → Preferences → Get Extensions**, click the top-right **`▾`** menu → **Install from Disk...**, and select **`blendqueue-blender-addon-v1.0.0.zip`** (or drag and drop the `.zip` directly onto the Blender window).

3. Open **`blendQueue.exe`** at least once so it registers its path automatically in `%APPDATA%\blendQueue\bridge.json` (or pick `blendQueue.exe` manually in the add-on's Preferences).

### Usage Inside Blender

- Click **Render → Add to blendQueue**, or open the **blendQueue** panel in **Output Properties** or the **3D Viewport Sidebar (`N`)**.
- If `blendQueue` is **already open**, the active `.blend` file is appended to the live queue immediately.
- If `blendQueue` is **not open**, hitting **Add to blendQueue** launches `blendQueue` automatically and queues the file right away.
- Options include **Auto-Save Before Adding**, **Pin Current Blender Version** (assigns your exact running Blender 4.5 / 5.0+ executable to that job), **Pin Active Scene**, and **Full Animation / Scene Frame Range / Current Frame**.

## Building from Source

Requires the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).

```bat
build-windows.bat
```

Or via CLI:

```bash
dotnet test
python3 -m unittest discover -s blender-addon/tests -v
python3 blender-addon/package_addon.py
dotnet publish src/BlenderBatchRender.App/BlenderBatchRender.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:PublishTrimmed=true -p:TrimMode=full -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -o dist/win-x64
```
