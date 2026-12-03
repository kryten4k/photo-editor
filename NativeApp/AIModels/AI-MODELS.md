# Local AI model bundle

All inference runs on this Windows PC through ONNX Runtime DirectML, with a CPU fallback. The models are included in the app output and do not download anything at runtime.

## Person segmentation

- Model: RTMDet-Ins-S, COCO instance masks, ONNX
- Source: https://huggingface.co/tori29umai/rtmdet-ins-onnx-person-masks/tree/e5218e8d47d7c50077f27f9893a28e0ef2ad5656
- Source license: Apache-2.0; upstream OpenMMLab. See `RTMDet-LICENSE` and `RTMDet-NOTICE.md`.
- File: `rtmdet-ins_s_640x640.onnx` (43,236,976 bytes)
- SHA-256: `9CD1787FBF3EB2BD64CC2D8154F41C036F5484B85599E1CBE0227A2DC5A4A08B`

## Masked image fill

- Model: LaMa `lama_fp32.onnx`, fixed input 512 × 512
- Source: https://huggingface.co/Carve/LaMa-ONNX/tree/c3c0c9e468934d62e79c329e35d82dd09ff8c444
- Source license: Apache-2.0. See `LaMa-LICENSE`.
- File: `lama_fp32.onnx` (208,044,816 bytes)
- SHA-256: `1FAEF5301D78DB7DDA502FE59966957EC4B79DD64E16F03ED96913C7A4EB68D6`

## Runtime

- NuGet: `Microsoft.ML.OnnxRuntime.DirectML` 1.24.4
- Transitive DirectML package: `Microsoft.AI.DirectML` 1.15.4
- `DirectML.dll` from the Microsoft.AI.DirectML package is copied beside the app. ONNX Runtime and DirectML package licenses/notices are included here.
- The runtime uses the installed Windows graphics driver; this project does not install or change GPU drivers. If DirectML cannot run a model on a particular adapter, the operation retries on CPU.
