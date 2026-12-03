# Native Windows preview

This is the native Windows photo editor. It uses the Windows photo picker and recent-file list, with global tone and colour adjustments, vibrance, per-colour HSL mixing and calibration, texture/clarity/dehaze/vignette/grain/glow effects, and manual sharpening and noise reduction. These adjustments use local CPU image processing rather than AI enhancement. The editor also has named brush masks with local adjustments and a size-matched circular brush cursor, live drag rotation, rectangular crop, a reviewable dust-spot scan/heal pass, local AI person segmentation and removal, undo/redo, JSON edit recipes, and JPEG export. Dust removal supports a manually painted/erased sky selection, a top-of-image scan area (60% by default), and click-to-heal manual spots for missed detections. Automatic suggestions are heuristic, so review each one before healing. The source photo is never overwritten.

## Run it

Double-click **Run Native Photo Editor.cmd** in the parent project folder. Keep the console window open while the editor is running. To close the editor, close its window; the console then closes too.

The project-local .NET 10 SDK and runtime are staged in `.dotnet-sdk` on Z:. The launcher points to that local runtime and does not modify the system-wide .NET installation or graphics drivers. ONNX Runtime with DirectML runs the bundled AI models locally, with CPU fallback. Recent file paths are stored in the user's Local AppData; image data is not.

## Local AI models

- Person masks: RTMDet-Ins-S, converted ONNX model from `tori29umai/rtmdet-ins-onnx-person-masks` (Apache-2.0; upstream OpenMMLab). The model detects people and provides editable instance masks. Its repository revision and SHA-256 are recorded in `AIModels/AI-MODELS.md`.
- Removal fill: LaMa `lama_fp32.onnx` from `Carve/LaMa-ONNX` (Apache-2.0). It fills a selected mask from surrounding image content; it may invent plausible detail and can struggle with large or complex backgrounds. Its repository revision and SHA-256 are recorded in `AIModels/AI-MODELS.md`.
- Photos are processed locally. The models are copied beside the app in the build output; no cloud call or per-use credit is involved.

## Rebuild

From the project folder, run:

```powershell
$env:DOTNET_CLI_HOME = Join-Path (Get-Location) '.dotnet-home'
$env:APPDATA = Join-Path $env:DOTNET_CLI_HOME 'AppData\Roaming'
$env:DOTNET_ROOT = (Resolve-Path '.\.dotnet-sdk').Path
& '.\.dotnet-sdk\dotnet.exe' build '.\NativeApp\LocalPhotoEditor.Desktop.csproj' --configuration Release -p:OutputPath=bin\Release\staged21\
```

The desktop launcher uses the staged release at `NativeApp\bin\Release\staged21`. Build to that same folder with `-p:OutputPath='bin\Release\staged21\'`; close and reopen the editor after rebuilding to load the new version.

The dust detector remains a heuristic and can suggest real detail as dust; review every spot before healing. Person removal is an early local AI workflow: detect person masks, review the red overlays, uncheck false detections, and remove selected people. Inpainting quality depends on visible background context. RAW development, automatic sky masking, panorama stitching, advanced looks, and a packaged installer are not implemented yet.
