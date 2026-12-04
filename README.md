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
- **Two Terminal Modes**:
  - **Built-in Live Terminal** — Runs headless Blender and streams live stdout/stderr inside the app with frame/sample progress, **Skip**, **Pause After Current**, **Resume**, and **Stop**.
  - **Open External Windows CMD** — Generates a UTF-8 `.bat` script with safe Windows quoting and launches it in `cmd.exe`.
- **Overnight Controls**: Engine (`-E`), Cycles GPU device (`--cycles-device`), scene (`-S`), extra CLI flags, **Save/Load Queue** (`.json`), **Export `.bat`**, **Continue on error**, and post-queue actions (`Beep`, `Open Output Folder`, `Sleep`, `Shutdown`).

## Building from Source

Requires the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).

```bat
build-windows.bat
```

Or via CLI:

```bash
dotnet test
dotnet publish src/BlenderBatchRender.App/BlenderBatchRender.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:PublishTrimmed=true -p:TrimMode=full -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -o dist/win-x64
```
