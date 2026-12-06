# Third-party notices

## Text recognition model

`models/textline/textline.onnx` (shipped with releases, not stored in this repository) is the
recognition half of PaddleOCR's PP-OCRv4 (`ch_PP-OCRv4_rec`), and `textline_keys.txt` is its
character list (`ppocr_keys_v1.txt`).

- PaddleOCR, https://github.com/PaddlePaddle/PaddleOCR, Copyright (c) PaddlePaddle Authors,
  licensed under the Apache License, Version 2.0 (http://www.apache.org/licenses/LICENSE-2.0).
- The ONNX form is from Guten OCR (`@gutenye/ocr-models` 1.4.2, https://github.com/gutenye/ocr),
  MIT licence.
- Changed in one respect: its input shape is fixed to 1 x 3 x 48 x 320 so that it loads without a
  dynamic shape.

It is run through ONNX Runtime (`Microsoft.ML.OnnxRuntime`, MIT licence, Microsoft).

## Trademarks

Star Citizen is a trademark of Cloud Imperium Games. Substrate is a fan-made tool and has no link
to Cloud Imperium Games or UEX.
