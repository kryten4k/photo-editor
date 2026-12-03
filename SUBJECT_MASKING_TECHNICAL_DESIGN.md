# Technical Design: Automatic Subject Masking

## Overview

This feature adds automatic subject masking to the native photo editor by reusing the existing AI person detection pipeline and the existing mask system. The result is a user-facing action that creates one or more brush masks from detected people, letting the user immediately use the mask for local adjustments, subject isolation, or follow-up editing workflows.

The implementation is intentionally conservative: it uses the current RTMDet-based person detection model and existing mask storage instead of introducing a new model pipeline or a new segmentation subsystem.

## Goals

- Automatically generate a mask from detected subject(s)
- Reuse the current ONNX detection model and mask data model
- Keep the feature non-destructive and easy to review
- Work with the current WPF UI and edit history model
- Integrate cleanly with the existing BrushMask system

## Non-goals

- Building a full generic subject segmentation model
- Creating a new object-detection pipeline for every category of subject
- Replacing the manual paint mask workflow
- Supporting massive multi-object segmentation beyond the current detection model

## Existing infrastructure to reuse

The project already contains:

- RTMDet ONNX detection model (`rtmdet-ins_s_640x640.onnx`)
- `DetectPeople(...)` logic in `MainWindow.xaml.cs`
- `BrushMask` model for mask storage
- local adjustments tied to masks
- preview rendering and mask overlay pipeline
- JSON edit recipe persistence

This feature will build on those pieces instead of adding a parallel pipeline.

## Proposed behavior

### User interaction

Add a button in the mask / AI section labeled:

- `Auto subject mask`

When clicked:

1. Detect people using the existing model if no detections are available yet.
2. Take the currently selected detections from the person candidate list.
3. For each selected person detection, generate a new automatic mask.
4. Insert those masks into the mask list and make the newest one active.
5. Refresh the UI and render the mask overlay.
6. Support undo/redo because the operation is treated as a normal document state change.

### Resulting behavior

- The generated mask is stored as a regular `BrushMask` with pixel alpha data.
- The user can immediately adjust the mask with all current mask controls.
- The mask can be saved, loaded, and exported through the normal recipe system.
- The auto-generated mask is not permanently destructive; it can be edited, cleared, deleted, or undone.

## Data model changes

No new persistent model is required beyond the existing `BrushMask` and `PersonCandidate` representations.

### Runtime-only helper logic

Implement a helper to convert a person detection mask byte array into a `BrushMask`:

- input: detected mask bytes from `PersonCandidate.Mask`
- size: same as preview image dimensions
- output: a `BrushMask` whose `Alpha` is set to 255 for each active detection pixel
- optional: generate a default name like `Subject 1`, `Subject 2`, etc.

## Implementation plan

### 1. Add UI hook

Add a new button to the existing native UI in `MainWindow.xaml` near the person and mask controls.

### 2. Add event handler

In `MainWindow.xaml.cs`, add a handler:

- `private async void AutoSubjectMask_Click(object sender, RoutedEventArgs e)`

### 3. Reuse detection pipeline

If no person detections exist yet, call the existing `DetectPeople(...)` routine to populate `_people`.

### 4. Create masks from detected subjects

Loop through selected detections and perform:

- allocate a `BrushMask`
- initialize alpha array to zero
- copy detected mask pixels into the alpha array
- set mask name based on the detection index
- add mask to `_masks`
- set `_activeMask` to the last created mask

### 5. Update UI state

- `RefreshMaskList()`
- `RenderPreview()`
- `PushHistory()`
- update status text

### 6. Preserve selectable AI review UX

Because the person candidate list already supports selection toggles, the auto-mask action should respect the selection state:

- only selected detections become masks
- if no detections are selected, show a helpful status message and do nothing

## Edge cases

- No person detections found
  - Status message: “No people were found. Try again or paint a subject mask manually.”

- No selected detections found
  - Status message: “Select at least one person detection before creating a subject mask.”

- Large image / several detections
  - Create a mask per selected detection, but keep the number of generated masks manageable.

- Mask generation before photo open
  - Guard against `_previewBase` or `_previewPixels` being null.

## Technical risks

### Risk: the person model only detects people, not all subjects
This is acceptable for the first implementation because the existing AI pipeline already does person detection and the project already models masks around selected subjects.

### Risk: some detections are false positives
This is mitigated by respecting the existing selected-state UI, which already allows the user to reject false detections before acting on them.

### Risk: mask creation can overlap or create confusing masks
This is manageable because each detection becomes its own named mask and the user can rename, clear, merge, or delete them later.

## Acceptance criteria

- User can click a button to automatically create a mask from detected people.
- The generated mask appears in the mask list.
- Selected detections become the mask alpha data.
- The mask can be edited with existing mask controls.
- The operation participates in undo/redo.
- The source photo remains unchanged.
- The feature works with current person detection logic and the existing AI model file.

## Implementation notes

This feature should not introduce a new AI model or a separate segmentation system. It should reuse the existing `DetectPeople` model and `BrushMask` architecture, which keeps the implementation consistent with the current product direction.
