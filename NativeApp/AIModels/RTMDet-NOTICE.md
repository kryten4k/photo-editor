# Notice

These ONNX files are converted from OpenMMLab MMDetection RTMDet-Ins COCO checkpoints.

- Upstream project: https://github.com/open-mmlab/mmdetection
- Deployment tooling: https://github.com/open-mmlab/mmdeploy
- Original model family: RTMDet-Ins
- Input shape: static 640x640
- Runtime target: ONNX Runtime CPUExecutionProvider

The upstream code and checkpoints are distributed under the Apache License 2.0. See `LICENSE`.

Conversion note:

MMDeploy v1.3.1 was used. For CPU-only conversion, the RTMDet-Ins MMDeploy rewrite was patched locally so `single_level_grid_priors()` receives `device=mask_feat.device`; this avoids an implicit CUDA default during ONNX export.
