# Dust Spot Detection & Healing Workflow Implementation Specification

## 1. Recommendation

The single highest-value feature to implement next is a robust, reviewable dust-spot detection and healing workflow.

This is the best next feature because:

- It is already partially implemented in both the browser prototype and the native Windows app.
- It directly addresses a common, high-value photo cleanup task.
- It is the strongest candidate for a trustworthy “first real editing win” for end users.
- It aligns with the project brief and the staged roadmap.
- It can be delivered as a defensible, review-first workflow without requiring a full end-to-end AI imaging stack.

In other words: this feature is the most mature, the most useful, and the least risky place to invest the next engineering cycle.

---

## 2. Objective

Build a reliable dust-removal workflow that:

- detects likely dust and sensor spots in a local photo
- presents candidates for human review
- lets the user select or reject each candidate
- applies non-destructive heal operations using a clone / texture-aware repair pass
- records changes in the edit history and recipe model
- preserves the original source image and supports undo/redo
- remains understandable and controllable for real users

This feature must be reliable enough to be worth trusting in daily use, not just a heuristic proof-of-concept.

---

## 3. Scope

### In scope
- Dust candidate scanning
- Candidate review UI
- Selection controls
- Healing pass and preview update
- Undo/redo integration
- Recipe serialization integration
- Performance optimization for large images

### Out of scope
- Full object removal workflows
- AI mask generation
- Panorama stitching
- RAW processing
- Installer packaging
- XMP interoperability

---

## 4. User stories

### Story 1: Review and remove spots
As a user, I want the app to find likely dust spots, show them on the image, and let me review them before healing.

### Story 2: Trust the workflow
As a user, I want to see which repairs are selected, how many remain, and how to undo or clear them.

### Story 3: Keep source files safe
As a user, I want the original photo to remain untouched while I review and apply dust repairs.

### Story 4: Save a non-destructive recipe
As a user, I want my dust-repair decisions saved in a recipe so they can be reopened and edited later.

### Story 5: Get a quick pass on real photos
As a user, I want detection to be fast enough to be useful on standard local photos without blocking the app.

---

## 5. Requirements

### 5.1 Functional requirements

1. The app shall scan the opened image for likely dust / sensor spots.
2. The app shall show candidate spots as overlay markers on the image.
3. Candidates shall be reviewable in a list with checkboxes or equivalent selection controls.
4. The user shall be able to select all, deselect all, and clear the scan.
5. The user shall be able to choose a detection sensitivity or strength value.
6. Healing shall apply only to selected candidates.
7. Repairs shall be non-destructive and reversible.
8. A repair shall be represented in the edit recipe.
9. The app shall allow undo/redo after applying repairs.
10. The app shall not overwrite the source photo.

### 5.2 Non-functional requirements

1. Detection should run on the local machine without cloud services.
2. The user should be able to review results before any destructive operation is applied.
3. The workflow should work on common JPEG and PNG images.
4. The app should remain responsive during scanning and healing.
5. The workflow should preserve edit history and recoverability.

### 5.3 Quality requirements

1. False positives should be low enough that the user can review them quickly.
2. Candidate scoring should be understandable to the user.
3. Heal operations must preserve local colour and texture consistency.
4. The system should gracefully handle large or noisy images.
5. If no quality candidate is found, the app shall say so clearly and not imply confidence.

---

## 6. Current state assessment

The current native implementation already contains most of the required building blocks:

- dust candidate scan logic in `MainWindow.xaml.cs`
- selection UI in the right-hand controls panel
- candidate overlay drawing in `RenderDustMarkers`
- repair application logic in `ApplyRepairs`
- recipe persistence via `SaveRecipe_Click` and `LoadRecipe_Click`
- history integration via `PushHistory` and `RestoreSnapshot`

However, the workflow is still a heuristic prototype. It is useful but not yet a trustworthy production feature.

The main weaknesses are:

- spot detection is overly aggressive and may classify real detail as dust
- clone patch selection is simple and may produce visible artifacts
- the workflow is missing a true confidence model and result quality controls
- repair data is not yet fully structured for quality validation and reproduction

---

## 7. Desired end state

The dust workflow should behave like this:

1. User opens a photo.
2. User clicks “Find likely dust spots.”
3. App scans image for candidates using a tuned heuristic and a confidence score.
4. App shows markers and candidate list.
5. User reviews candidates and rejects false positives.
6. User clicks “Heal selected.”
7. App applies only selected repairs as non-destructive in-memory operations.
8. App updates preview instantly.
9. User can undo or save recipe.
10. App exports a clean JPEG copy without touching the source.

---

## 8. Detailed design

### 8.1 Data model

Add or formalize the following entities:

#### DustCandidate
- `Id` (GUID or numeric index)
- `X` / `Y` in image coordinates
- `Radius`
- `Score`
- `Selected`
- `ConfidenceTier` (e.g. High / Medium / Low)
- `CloneX` / `CloneY`
- `PatchStats` metadata
- `Reason` or explanation for debugging / QA

#### Repair
- `X`, `Y`, `Radius`
- `CloneX`, `CloneY`
- `SourceImageVersion` or document revision token (optional future enhancement)
- `CreatedAt`
- `Strength`
- `Selected` (not strictly needed after creation, but useful for review)

#### DustScanResult
- `Candidates`
- `ScanVersion`
- `Timestamp`
- `Sensitivity`
- `ImageWidth`
- `ImageHeight`
- `Summary` (counts by confidence tier)

#### Recipe extension
Add to the recipe schema:

- dust scan metadata
- candidate confidence values
- applied repair list with positions and clone patch info
- optional scan revision metadata

### 8.2 Core algorithm

#### Candidate detection flow
1. Convert source image to grayscale.
2. Sample candidate pixels using a multi-scale local contrast approach.
3. Measure local contrast and texture around each pixel.
4. Reject low-signal regions, edge-heavy regions, and foliage / high-texture surfaces.
5. Rank candidates by score and confidence.
6. Deduplicate candidates within a local radius.
7. Return only the strongest candidates up to a maximum count.

#### Clone patch matching flow
1. For each candidate, compute target patch stats around the spot.
2. Search nearby candidate areas for the best matching source patch.
3. Prioritize local-tone and local-texture similarity.
4. Reject patch candidates that are too close to the same feature cluster or too visually different.
5. Use a clone patch that minimizes pattern mismatch and colour drift.

#### Repair application flow
1. Use the original image pixels as the stable source.
2. For each selected repair, compute a blended replacement in the target spot.
3. Apply a soft edge falloff so the repair integrates naturally.
4. Respect mask/detection weighting and handle alpha blending carefully.
5. Record the repair in history and recipe.

---

## 9. UI / UX requirements

### 9.1 Controls
The existing controls are mostly good; they should be refined rather than replaced.

Required controls:
- “Find likely dust spots” button
- detection strength slider
- selection helpers: select all, select none, clear scan
- candidate list with labels and checkboxes
- heal selected button
- status text area with quality warnings
- undo button and recipe save option

### 9.2 Candidate display
Each candidate should show:
- a numeric score or confidence value
- a small radius marker on the image
- a label like: `Spot · score 72` or `Spot · confidence high`

### 9.3 User experience expectations
- The user must not be forced to heal every candidate blindly.
- The app should clearly explain that dust detection is heuristic.
- The button label should change dynamically to reflect how many candidates are selected.
- The app should show a clear “nothing selected” state if the user has not chosen any candidate.

---

## 10. Implementation plan

## Phase A — Detection refinement

### Task A1: Add confidence scoring
- Replace raw score-only heuristics with a confidence bucket model.
- Example buckets: High, Medium, Low.
- Use score plus local texture metrics.

### Task A2: Add stronger noise rejection
- Reject areas with strong texture or gradient variations.
- Reject oversaturated or line-heavy regions.
- Reject candidates that are too close to high-frequency edges.

### Task A3: Improve candidate deduplication
- Combine nearby candidate points.
- Keep the strongest candidate in each cluster.

### Task A4: Add scan summary output
- Count high/medium/low confidence candidates.
- Display a summary in the status area.

## Phase B — Heal quality improvement

### Task B1: Use a stable source buffer
- Continue to use a single source buffer per heal pass.
- Avoid re-sampling from already modified pixels.

### Task B2: Improve clone search
- Search in multiple directions and scales.
- Use texture and color difference metrics.
- Reject patch matches that are too visually different.

### Task B3: Add feathering and fade edges
- Replace the current hard-edged repair logic with a smoothed alpha falloff.
- Improve integration with local image gradients.

### Task B4: Add repair validation
- Check if the patch result contains large colour jumps.
- Reject or warn if the repair fails quality heuristics.

## Phase C — Review workflow quality

### Task C1: Candidate selection persistency
- Keep selected state within the current scan result.
- Allow the user to change their selection and re-run the selection summary.

### Task C2: Batch actions
- Select all / select none / clear scan / heal selected actions must all update the summary correctly.

### Task C3: Scan state management
- The app must clearly distinguish between a completed scan and a repair list.
- The app should allow scanning again to generate a fresh candidate set without corrupting previous changes.

## Phase D — Persistence and serialization

### Task D1: Extend recipe schema
- Add dust scan data to the JSON recipe format.
- Ensure old recipes remain loadable.

### Task D2: Snapshot repair state
- Add repair metadata in the history snapshot layer.
- Keep recipe round-trips stable and deterministic.

### Task D3: Validation on recipe load
- Validate candidate list and repair geometry before accepting a loaded recipe.

---

## 11. Architecture changes

### 11.1 Recommended service extraction

The following should be extracted from `MainWindow.xaml.cs` into dedicated classes:

- `DustDetectionService`
  - candidate detection and scoring
  - edge rejection logic
  - confidence modeling

- `RepairService`
  - clone patch matching
  - repair application
  - alpha blending
  - quality validation

- `DustScanSession`
  - full scan state, results, and selection state

- `EditRecipeService`
  - recipe serialization and validation

- `HistoryService`
  - snapshot management and restore logic

### 11.2 Why this is necessary

The file currently mixes UI, image processing, AI, and state management in a single class. That pattern makes feature-quality improvement harder and slower.

Extracting these pieces will make the dust workflow easier to improve without destabilizing the rest of the app.

---

## 12. Detailed algorithm requirements

### 12.1 Candidate detection requirements

For each pixel or a sampled candidate grid:

- compute local luminance variance
- compute local contrast around the point
- compute local texture / gradient magnitude
- reject if the sample is near strong edges or in a high-texture area
- score based on compact dark spots with low surrounding texture
- prefer repeated consistent matches across multiple scales

### 12.2 Repair requirements

For each selected spot:

- compute the target region radius
- compute the source clone patch from nearby background detail
- compare mean RGB and variance
- use a smooth transition around the patch edge
- reject patch if the result would be visibly inconsistent

### 12.3 Quality heuristics

Candidate should be rejected if:

- it sits on a high-contrast edge
- it is inside a high-frequency texture cluster
- it is too large for the local region
- the surrounding neighbourhood is not stable enough to clone from
- the score is too low or inconsistent across scales

Repair should be rejected if:

- candidate source patch is too similar to the target and would leave a seam
- patch colour difference is too large
- region boundaries become visibly obvious
- the patch cannot be sampled safely within bounds

---

## 13. Testing strategy

### Unit tests
- candidate scoring rejects obvious false positives
- duplicate candidates are collapsed correctly
- patch selection prefers consistent texture matches
- recipe serialization round-trips dust repair data
- history snapshots restore dust repairs correctly

### Integration tests
- open photo and run dust scan
- select subset of candidates
- heal selected spots
- undo the operation
- export JPEG and confirm original image is unchanged

### Visual validation
- test on real sample photos containing:
  - sensor dust
  - smooth sky
  - foliage
  - edge-heavy regions
  - shadows and noise
- compare repair output against expectation

### Regression checks
- repeated scan / clear scan / re-scan should remain stable
- recipe load after repair should restore candidate and repair state without corruption

---

## 14. Acceptance criteria

### Functional acceptance criteria
- User can run a dust scan on a loaded image.
- Candidate list shows selectable repair points.
- User can select, deselect, clear, and heal selected spots.
- Heal applies only to selected candidates.
- Repairs are included in undo/redo.
- Original file remains unchanged.
- Recipe save/load preserves dust repairs.

### Quality acceptance criteria
- False positives are reduced enough that users can assess candidates quickly.
- Candidate confidence is clear and visible during review.
- Repair output looks natural and minimally visible.
- The app remains responsive during scanning and repair work.

### Stability acceptance criteria
- Repeated scans do not corrupt state.
- User actions remain recoverable after undo, redo, and recipe reload.
- The app handles empty or low-noise images without errors.

---

## 15. Risks and mitigations

### Risk 1: False positives remain too high
Mitigation:
- add stronger local texture and edge rejection
- improve confidence tiers
- present candidate review before heal

### Risk 2: Clone patch looks artificial
Mitigation:
- improve patch matching score and feathering
- use multi-scale patch comparisons
- reject poor matches

### Risk 3: Performance degrades on large images
Mitigation:
- sample candidate grid rather than every pixel
- use multi-scale sampling
- separate preview and final render logic

### Risk 4: Recipe state becomes inconsistent
Mitigation:
- extend recipe model carefully
- validate loaded data before apply
- add backward-compatible parsing for legacy recipes

---

## 16. Suggested implementation order

1. Add confidence scoring and candidate filtering
2. Improve deduplication and scan summary
3. Improve clone patch matching and repair quality
4. Add robust UI selection summary and state management
5. Extend the recipe model and history record
6. Validate on real sample photos
7. Polish performance and user messaging

---

## 17. Deliverables for this feature

By the end of this implementation cycle, the project should have:

- a dependable dust scan workflow
- a review-first healing interaction
- a reliable non-destructive repair model
- improved confidence and quality control
- stable recipe/history support

This will move the project from a proof-of-concept editing workflow into a genuinely usable local maintenance tool.

---

## 18. Final outcome

This is the correct next feature because it brings the app closer to a real, confidence-building editing experience without requiring the full complexity of deep AI mask generation or multi-image processing. It is both immediately valuable and a strong foundation for future workflows.
