# Glyph network (ping tag digits)

Training code for `models/glyphnet.bin`, the small network `Mining.Reader.Ping.GlyphNet` uses to name each digit of the
Argo ping marker at the game's default FOV. Nothing trained or captured is committed: the weights (`models/`, git-ignored)
come from the user's own captures plus renders of the HUD font.

- `seg.py`   – finds the marker (orange pin) and cuts its digits; the same steps as `PlateTagReader` (C#). `LABELS` = the
  hand-labelled captures (frame name -> number shown).
- `glyphnet.py` – real glyphs from the labelled captures + synthetic tags rendered with Blender Pro, a 3-conv network, training
  and a leave-tags-out cross-validation (`python glyphnet.py cv`; last run: 131 of 131 held-out glyphs, 23 of 23 tags).
  `python glyphnet.py train` writes `glyphnet.pt`.
- `export.py` – folds batch norm into the convolutions and writes `glyphnet.bin` (+ parity vectors for the C# test).

Setup used: Python 3.14 venv in `C:\MiningTraining\ml\venv` with `numpy opencv-python pillow` and `torch` (CUDA 12.8 build,
RTX 5080). Captures in `C:\MiningTraining\raw` (`<manufacturer>-fov<fov>-<seq>.png`). After training: copy
`glyphnet.bin` to the repository's `models\` folder and rebuild the app (it is copied beside the exe).
The scripts' paths are the author's machine's; edit the constants at the top.
