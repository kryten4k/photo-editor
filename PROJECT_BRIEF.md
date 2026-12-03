# Local Photo Editor

## Purpose

Build a simple local-first photo editor focused on the editing tools the user values. This is a personal-use project; making money is not a goal. Prefer free and open-source software, libraries, and models, following the terms of each license. Do not use Adobe code, assets, model data, or copied branding. The application does not need cloud storage, accounts, or an online photo library. The user manages their own files and backups.

## Non-destructive editing requirements

- Treat source RAW files as read-only. Never write edits into or replace an original RAW.
- Store edits beside the source image in versioned sidecar data. Support XMP for compatible metadata and Adobe workflows where practical; retain a clearly separated application-owned edit recipe for settings, masks, and history that cannot be represented portably.
- Keep an edit history with repeated undo/redo and named restore points. “Reset to original” must clear the recipe while preserving the source.
- Detect external file changes and avoid silently overwriting newer sidecar data.
- Export rendered copies, initially JPEG and TIFF, with a choice of output folder.

## Editing scope requested so far

### Global adjustments

- Auto adjustment and black-and-white conversion
- Exposure, contrast, highlights, shadows, whites, blacks
- Temperature, tint, colour, vibrance, saturation
- Texture, clarity, dehaze, vignette, grain, and glow

### Selective adjustments and masks

- Manual brush and gradient masks with refinement
- Automatic sky, landscape, water, background, object, and people masks
- Apply the global tone and colour controls locally through a selected mask
- Adaptive landscape / sky presets as a later enhancement

### Retouching and geometry

- First priority: find and remove sensor/lens dust spots, with candidates shown for review before healing
- Second priority: mask and heal/remove people, rubbish, and other unwanted objects
- Optional sky replacement, with edge refinement
- Free crop, small-angle rotation, and horizon straightening

### Photo merging

- Select overlapping photos and stitch a panorama

## Staged implementation

1. Build the standalone local editor as the product, rather than sending the user to another editor. Reuse suitable libraries and models only as internal components, with their licenses respected.
2. Implement dust-spot detection and reviewable non-destructive healing first.
3. Add local AI-assisted person/object selection and removal after the dust workflow is useful.
4. Keep all project code, model files, caches, dependencies, and installer/build output on the Z: drive where practical; avoid filling the C: drive with project data.
5. Work toward a simple Windows installer that bundles the application, inference runtime, and redistributable model files so it can run offline after installation. Do not install or modify graphics drivers. Keep a CPU fallback where practical.
6. Preserve original images, sidecar edits, undo/redo, and export behavior throughout. Verify each milestone on copies of sample photos before treating it as complete.

## Compatibility note

XMP can carry metadata and some develop settings, but different editors use different processing recipes. Adobe-specific masks and heavier AI edits may use Adobe-specific sidecar data. Cross-application compatibility should be treated as best-effort and verified with sample files; the app's own edit recipe must remain complete and recoverable even when another editor cannot interpret it.

## Scope boundary

This project is separate from Voice Narrator. It targets local files on the user's computer. Cloud services, accounts, collaboration, mobile synchronization, and publishing are out of scope unless requested later.

## Storage and deployment preference

The project and large AI assets should be developed and staged on the Z: drive, which currently has ample free space. C: drive space is being cleared and should not be used as the default destination for model downloads or build output. The target is Windows only for now. The eventual installer should install and uninstall the app and its bundled AI components without deleting the user's photos or edit sidecars.

## Application direction

- The browser page is a temporary prototype, not the intended product.
- Move toward a standalone native Windows application so opening and revisiting local photos does not depend on browser site permissions or browser-specific file-handle behavior.
- Use the Windows file picker for user-selected photos. Store their paths and edit references in app-owned local data, while keeping source photos untouched.
- Keep the UI, edits, and file access local. Do not require browser login, cloud accounts, or a remote service.
- The external Edge preview asked for per-photo read permissions when revisiting files. This browser limitation is a reason to prioritize the native app path.

## Current prototype status

The browser preview has an early local dust-spot scan that marks likely small isolated spots, lets the user select candidates, and applies reversible clone-style repairs. It is a heuristic prototype, not a trained AI detector; candidate review is required, and detection/healing quality still needs feedback from real photos. Selected repairs are included in undo/redo and the app's JSON recipe.

The native Windows preview is now in `NativeApp`. It has Windows photo open/recent-file access, global tone and color controls, named brush masks with per-mask adjustments, live drag rotation, rectangular crop, heuristic dust suggestions with select all/none and clear scan, clone-style healing, undo/redo, JSON recipe save/load, and JPEG export. The original photo is kept read-only. Build output and the .NET 10 SDK/runtime are staged on Z:. Automatic AI selections/removal, RAW processing, advanced looks, panorama stitching, and a bundled installer remain future work. The native dust detector is a first port and is not yet an accuracy improvement over the browser prototype.
