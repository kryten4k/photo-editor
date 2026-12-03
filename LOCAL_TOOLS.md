# Local tool inventory

Checked on 10 November 2026. No software was installed, changed, or launched during this inventory.

| Tool | Detected installation | Version observed | Initial role |
|---|---|---:|---|
| darktable | `C:\Program Files\darktable\bin\darktable.exe` | 5.4.1 | Main local RAW editor candidate; check XMP, edit history, masking, and AI features in this installed build. |
| Hugin | `C:\Program Files\Hugin\bin\hugin.exe` | Not yet queried | Panorama stitching candidate. |
| Hugin PTBatcherGUI | `C:\Program Files\Hugin\bin\PTBatcherGUI.exe` | Bundled with Hugin | Panorama batch-processing tool. |
| RawTherapee | `C:\Program Files\RawTherapee\5.12\rawtherapee.exe` | 5.12 (installation folder) | Additional local RAW processing candidate. |

The executables were not found through the shell's normal command lookup, but the files are present in Program Files. They can be run by full path. The project should evaluate these installed tools before implementing equivalents.

## Next assessment

- Check whether the installed darktable build has AI support enabled and which mask models are available.
- Compare its editing, retouch, history, and sidecar workflows against the requested feature list.
- Confirm Hugin's installed version and a practical panorama workflow.
- Use copies of sample photographs for any later workflow checks; keep source RAW files read-only.
