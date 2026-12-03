# Free local tools: first comparison

Checked 10 November 2026. This comparison uses the requested editing list, the local installations, the installed darktable preferences, and the linked project documentation. It is a first-pass feature map, not a full hands-on quality test.

## Summary

The strongest no-cost starting combination already on the computer is:

- **darktable 5.4.1** for RAW development, non-destructive XMP edits, history, global adjustments, masks, fine straightening, and spot/object retouching.
- **Hugin** for panorama alignment and stitching; it can use darktable or RawTherapee to develop RAWs to TIFF during the panorama workflow.
- **RawTherapee 5.12** as another RAW processor, with sidecar recipes and extensive local adjustment tools.

These are existing applications, not a new unified app. The major remaining gap against the requested Lightroom features is convenient automatic semantic masking (especially sky, landscape, and people) and automatic/generative removal of larger objects. The installed darktable preferences did not show an AI section, so those features are not confirmed in the installed build.

## Feature map

| Requested capability | Existing local fit | Notes |
|---|---|---|
| Preserve RAW originals; save edit state alongside images | darktable `.xmp`; RawTherapee `.pp3` | Both use non-destructive processing recipes. RawTherapee's PP3 files are not Lightroom XMP edit recipes. |
| Undo and restore earlier edits | darktable history stack, snapshots, and duplicates | Most aligned with repeated rollback and alternate edit versions. |
| Exposure, contrast, tonal range, white balance, colour, detail, effects | darktable and RawTherapee | Both provide broad global-development controls; terminology and results differ from Lightroom. |
| Local changes to water/background/parts of a scene | darktable drawn and parametric masks; RawTherapee Local Adjustments | Manual/parametric masking is available. Automatic masks depend on AI support and models. |
| Automatic sky/landscape/people selection | Not confirmed in installed darktable 5.4.1; not established for installed RawTherapee 5.12 | Treat as a future add-on/model evaluation, not an existing capability. |
| Dust and small spot cleanup | darktable Retouch; RawTherapee RT-spots/local tools | Healing/cloning can remove spots; the amount of automatic dust discovery needs workflow evaluation. |
| Remove people or larger unwanted objects | darktable Retouch and RawTherapee retouch tools can help manually | Neither is confirmed here as equivalent to Lightroom's AI/generative person removal. |
| Small crop/rotation/horizon correction | darktable Rotate and Perspective; RawTherapee geometry tools | darktable supports fine angle correction from a line along the horizon. |
| Panorama stitching | Hugin | Dedicated panorama tool with alignment, blending, crop/straighten, and TIFF/JPEG/PNG output. Can work from RAW via a configured RAW converter. |

## Suggested order

1. Keep the originals untouched and treat sidecars as the source of edit state.
2. Use darktable as the primary editor to assess the adjustment, masking, history, retouch, and straightening workflows.
3. Use Hugin for panoramas, with RAW development settings handled by darktable or RawTherapee.
4. Check whether a compatible AI build/model can provide useful local sky, landscape, and person masks. If not, compare legitimate free local models before writing a new mask tool.
5. Consider a simple local helper application only after this reveals a real workflow gap. It can organize launches, open folders, and connect exports without copying Adobe code or interface assets.

## Sources

- darktable project and license: https://github.com/darktable-org/darktable
- darktable XMP editing, masks, and retouch manuals: https://darktable-org.github.io/dtdocs/en/
- darktable's documented Lightroom XMP import limits: https://darktable-org.github.io/dtdocs/en/overview/sidecar-files/sidecar-import/
- RawTherapee sidecars: https://rawpedia.pixls.us/sidecar_files_-_processing_profiles/
- RawTherapee Local Adjustments: https://rawpedia.pixls.us/local_adjustments/
- Hugin assistant and stitching: https://hugin.sourceforge.io/docs/manual/Hugin_Assistant_tab.html
- Hugin RAW import through darktable or RawTherapee: https://hugin.sourceforge.io/docs/manual/Hugin_Raw_Import.html
