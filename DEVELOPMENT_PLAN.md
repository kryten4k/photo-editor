# Local Photo Editor Development Plan

## 1. Project summary

This project is a local-first photo editor for Windows, designed to preserve the original source photo and keep edits in non-destructive sidecar data. The product direction is a standalone native desktop app, while the browser page is a temporary prototype used to validate ideas before committing to the Windows app.

The current codebase has two major implementations:

- Native Windows app in `NativeApp/`, built in WPF with .NET 10 and ONNX Runtime DirectML.
- Browser prototype in the project root (`local-photo-editor.html` + `local-photo-editor-server.js`), used as a local prototype for editing workflows.

The native app is the real product path. It already supports essential editing workflows, but it remains a prototype rather than a complete production editor.

---

## 2. Technology stack

### Native app

- Language: C#
- UI framework: WPF
- Runtime: .NET 10 for Windows
- Image processing: `System.Windows.Media.Imaging`, `WriteableBitmap`, `FormatConvertedBitmap`, `CroppedBitmap`, custom pixel manipulation
- Model inference: ONNX Runtime + DirectML
- Fallback: CPU inference if DirectML is unavailable
- Persistence: JSON recipe files and recent-file metadata stored in app-local locations
- Deployment target: Windows desktop

### Browser prototype

- HTML + CSS + JavaScript
- Node.js static local server
- Runs locally in the browser without cloud upload

### AI model stack

- Person detection: RTMDet-Ins-S ONNX model
- Inpainting / fill: LaMa ONNX model
- Models shipped with the app and copied to output folders during build

---

## 3. Implemented features

### 3.1 Native app features already implemented

#### Core image handling
- Open local photo files from the desktop app
- Track recent files in Local AppData
- Keep the original file read-only and untouched
- Save and load edit recipes in JSON
- Export edited image as JPEG
- Undo/redo for edit history
- Reset edits to restore a clean baseline

#### Global editing
- Exposure
- Contrast
- Highlights
- Shadows
- Whites
- Blacks
- Temperature
- Tint
- Saturation

#### Rotation and crop
- Live drag rotation
- Rotation slider control
- Reset rotation
- Rectangular crop
- Reset crop

#### Mask-based local adjustments
- Create multiple named masks
- Paint masks with a brush
- Brush size control
- Clear selected mask
- Per-mask adjustments for the same global controls
- Red overlay preview while painting

#### Dust spot detection and repair
- Heuristic dust candidate scanning
- Candidate list with reviewable selections
- Select all / select none / clear scan
- Clone-style repair for selected dust spots
- Repairs recorded in history and recipe data

#### AI-assisted person removal
- Person detection using RTMDet-Ins-S ONNX model
- Candidate person masks with selection toggles
- Local inpainting using the LaMa model
- Removal results integrated into the edit history and recipe data

#### UI and workflow support
- Native Windows UI with controls grouped by section
- Status messages and clear user guidance
- Build outputs staged in a local project folder on Z:

### 3.2 Browser prototype features already implemented

- Local photo open workflow
- Global adjustments panel
- Dust scan and heal workflow
- Mask brush workflow
- Save recipe / export functionality
- Recent history storage in browser-local storage / IndexedDB-like patterns

These prototype features validate the interaction model but are not the final production app.

---

## 4. Incomplete features and gaps

### 4.1 Major incomplete features

#### RAW processing and non-destructive RAW editing
- RAW files are intended to be read-only
- No robust RAW decode pipeline is implemented yet
- No RAW-specific develop workflow is present

#### XMP / interoperability sidecar strategy
- Requirements mention XMP and Adobe compatibility as a future consideration
- No real XMP writing or metadata exchange path is implemented yet

#### Automatic selection masks
- Sky masking
- Landscape masking
- Water masking
- Background masking
- Object masking
- People masking beyond the simple detection prototype

#### Advanced local adjustments
- Texture
- Clarity
- Dehaze
- Vignette
- Grain
- Glow
- Adaptive presets

#### Retouching workflows beyond dust spots and people
- Dust spot detection quality and acceptance workflow still not production-grade
- Object removal for clutter / rubbish / unwanted details not implemented at depth
- Sky replacement and edge refinement not implemented
- Free crop and horizon straightening are limited compared to the intended roadmap

#### Photo merging / panorama stitching
- Not implemented

#### Installer and packaging
- Native app is not packaged into a Windows installer
- Bundle strategy for AI models and runtime is not complete

#### Performance and robustness work
- Some logic is tightly coupled to image preview rendering
- Iteration speed for large image operations is still limited
- UI can become fragile during complex render / preview flows

### 4.2 Partially implemented features

- Dust scan is available, but is heuristic and can misclassify real detail as dust.
- Person removal works, but depends on model quality and mask context; result quality is uneven.
- Masks are implemented, but not yet powerful enough for full selective editing workflows.
- Edit recipe save/load works, but is application-specific and not portable to third-party workflows.
- Recent-file tracking is simple and local, but not a full project-level asset management layer.

---

## 5. Prioritized development order

This is the recommended implementation order for the project.

### Priority 1 — Stabilize the editing core

1. Dust spot detection and repair quality
2. Undo/redo reliability and snapshot safety
3. Recipe validation and recovery safety
4. Render pipeline correctness with crop / rotation / mask overlay interactions

Why first:
- These are the features defined as the first real value and are already present in the codebase
- They underpin the rest of the editor’s trustworthiness
- They make the app safe and usable before expanding into AI-heavy features

### Priority 2 — Expand selective editing

5. Better mask tools (gradient masks, auto-selection refinement)
6. More advanced local adjustments
7. Improved object/person removal quality
8. Better mask review UX and confidence controls

### Priority 3 — Advanced retouching and extension features

9. Dehaze, grain, glow, texture, clarity
10. Horizon straightening and geometric refinement
11. Sky replacement and cleanup tools
12. Object removal workflow for general clutter

### Priority 4 — Advanced imaging and merging

13. Panorama stitching
14. RAW development pipeline
15. XMP / sidecar metadata compatibility
16. Installer and bundled deployment

### Priority 5 — Product hardening and release readiness

17. Performance optimization
18. Automated tests and regression checks
19. Crash handling and recovery
20. Packaging, update flow, and app-level configuration

---

## 6. Feature complexity estimates

| Feature / area | Estimated complexity | Notes |
| --- | --- | --- |
| Global tone controls | Low | Already implemented and stable |
| Rotation and crop | Low | Already implemented and usable |
| Mask painting | Medium | Works, but can be improved with more refined mask behavior |
| JSON recipe save/load | Low-Medium | Functional but limited in capability |
| Dust spot scanning and healing | Medium | Heuristic, requires tuning and review |
| Person mask detection | Medium-High | Model integration exists, but quality and robustness need work |
| Person inpainting | Medium-High | Local AI pipeline exists, but quality is still experimental |
| Auto-selection masks | High | Requires substantial model and UX work |
| RAW processing | High | Large engineering task with camera pipeline considerations |
| XMP and sidecar compatibility | Medium-High | Requires standards-compliance and compatibility design |
| Panorama stitching | High | Multi-image alignment and blending complexity |
| Sky replacement | High | Requires segmentation + compositing + edge refinement |
| Installer / deployment | Medium | Packaging is achievable but should be treated as a release project |
| Architecture cleanup | Medium | Necessary to support long-term growth |
| Test automation | Medium | Needed for regressions as feature count grows |

---

## 7. Technical debt

### 7.1 Current debt items

1. Monolithic UI/controller design
   - The WPF window contains most application logic in one large class.
   - This makes the project harder to maintain, test, and extend.

2. Hard-coded image pipeline assumptions
   - Many operations assume a preview-oriented pipeline rather than a full layered editing architecture.

3. Heuristic dust detection logic
   - Good for early validation, but not trustable enough for production.

4. AI inference embedded directly in UI workflow
   - Model loading and inference are mixed into the window logic instead of a dedicated service layer.

5. Limited separation of concerns
   - Rendering, editing state, history, mask logic, AI model logic, and persistence are not cleanly isolated.

6. Minimal automated validation
   - There are no clear tests for regressions in image processing, masking, or recipe compatibility.

7. History state and visual state can drift
   - Snapshot logic exists, but multi-feature state transitions are fragile as the app grows.

8. Browser prototype code is not aligned with the native architecture
   - The browser version is a temporary design exercise, not a shared codebase.

### 7.2 Risks caused by this debt

- Changes to one part of the app may break unrelated editing functionality.
- AI and rendering logic is harder to optimize or replace.
- Migration to advanced features will be slower and riskier.
- Production release readiness is delayed by accumulated incremental changes.

---

## 8. Recommended architecture improvements

### 8.1 Introduce a layered app architecture

Recommended layers:

- UI layer
  - WPF views and controls only
- Editing domain layer
  - image state, masks, adjustments, crop, rotation, history
- Image processing layer
  - adjustments, blending, repair ops, crop/rotate operations
- AI services layer
  - detection, segmentation, inpainting, model loading, fallback logic
- Storage / serialization layer
  - recipe save/load, recent files, metadata, sidecar logic
- Diagnostics / validation layer
  - render checks, quality checks, warnings, recoverability

This will keep WPF-specific concerns away from the real editing logic.

### 8.2 Split `MainWindow.xaml.cs` into focused services

Suggested areas to extract:

- `PhotoDocument` / `EditSession`
- `AdjustmentEngine`
- `MaskManager`
- `RepairEngine`
- `HistoryManager`
- `RecipeRepository`
- `AiInferenceService`
- `RenderPipeline`

This will reduce the large “god class” pattern currently visible in the code.

### 8.3 Build a proper edit model

Instead of isolated variables and ad hoc lists, define a canonical document state such as:

- source image metadata
- render source
- crop/rotation state
- global adjustments
- mask collection
- repair records
- AI inpaint patches
- history snapshots
- serialization recipe model

This makes the system easier to reason about and safer for undo/redo and export.

### 8.4 Separate preview rendering from final export rendering

Today, preview and final export are closely tied. A cleaner design should use:

- a preview pipeline optimized for responsiveness
- a full render pipeline for export and save
- a shared logic layer so both paths behave consistently

### 8.5 Add validation and quality gates

- Validate every recipe before loading
- Validate generated masks before inpainting
- Validate AI outputs before applying them to the document
- Add warnings when a model output is low-confidence or unusual

### 8.6 Create testable image-processing units

These should be independent from the UI:

- adjustment application functions
- crop / rotation helpers
- dust candidate detection functions
- repair application logic
- recipe save/load round-trip tests

### 8.7 Prepare for layered non-destructive storage

Define a future-safe architecture for:

- source image metadata
- application-owned edit recipe
- XMP-compatible metadata
- sidecar compatibility layer
- external file change detection

This is critical for the project’s statement of preserving originals and avoiding silent overwrite.

---

## 9. Milestone plan

## Version 0.1 — “Reliable local edit prototype”

Goal: make the current project dependable and safe for day-to-day editing.

### Scope
- Stabilize global adjustments and crop/rotation workflow
- Improve history and undo/redo safety
- Harden recipe save/load
- Make dust scan safer and more reviewable
- Improve preview render stability
- Add better status text and validation messaging

### Deliverables
- Stable local editing on selected sample photos
- Reproducible recipe round-trips
- Working basic non-destructive edit flow
- Better confidence in the dust-spot workflow

### Complexity
- Medium overall

---

## Version 0.2 — “Selective editing and AI review workflow”

Goal: make local selective editing significantly more useful.

### Scope
- Improve dust detection accuracy and confidence scoring
- Improve person mask detection and review UX
- Add better false-positive controls for detected masks
- Add improved mask editing and refinement behaviors
- Add more selective local adjustment controls that are easier to reason about
- Improve output and inpaint quality under realistic conditions

### Deliverables
- Usable person removal and dust healing on real sample photos
- Review-first AI acceptance flow
- Better local selective editing quality

### Complexity
- Medium-High

---

## Version 0.3 — “Advanced retouching and production readiness”

Goal: bring the editor closer to a complete photo-editing tool for targeted user workflows.

### Scope
- Advanced object removal workflow
- Better mask generation and refinement
- Horizon straightening and geometry refinement
- Sky replacement / edge-aware compositing
- Dehaze, clarity, texture, vignette, grain, glow
- Better sidecar and metadata strategy
- Better performance optimization

### Deliverables
- Strong retouching tools for common cases
- More polished selective edits and advanced looks
- Better project readiness for non-trivial photo work

### Complexity
- High

---

## Version 1.0 — “First production local photo editor”

Goal: a stable, usable local photo editor with clear product boundaries and quality expectations.

### Scope
- End-to-end non-destructive editing workflow
- Reliable RAW-safe and sidecar-safe behavior
- Strong local AI review workflow with clear user trust signals
- Export workflows and final output quality
- Installer and deployment packaging
- Validation on representative photo libraries
- Documentation and supportability

### Deliverables
- Windows native app that can be installed and run locally without cloud dependency
- Competent local editing workflow for the covered use case
- Ready for real-world use by end users on local files

### Complexity
- High

---

## 10. Recommended immediate next step

The next engineering priority should be:

1. Refactor the app to separate UI, document state, rendering pipeline, and AI services.
2. Stabilize the dust-spot detection + repair workflow as the flagship feature.
3. Harden save/load/history safety and validation.
4. Only then expand into automated masks and advanced AI retouching.

This creates the foundation for the later 0.2 and 0.3 milestones without allowing the app to become a fragile “big monolith” that is difficult to extend.

---

## 11. Final assessment

The project has a strong foundation and a good local-first direction. It already has a real desktop app, meaningful editing capabilities, and working AI-assisted workflows. However, it remains in the prototype-to-early-product stage. The biggest risk is not lack of ideas or features—it is architectural scale and quality control as the app grows.

The most effective path forward is to make the current editing workflow dependable, modular, and review-friendly before increasing the scope of advanced AI and merging features.
