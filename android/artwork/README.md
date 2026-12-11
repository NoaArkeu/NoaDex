# Android launcher artwork

The user selected an existing image from their Pictures folder for this app.
`noa-avatar-source.png` is the supplied Noa avatar, copied from `noa.png`.
Run `python scripts/build_android_icon.py` (Pillow) to rebuild launcher resources
and `launcher-preview.png`. The exterior near-white background is removed by
a border flood fill; the white collar is retained.

The adaptive foreground uses a 108dp canvas with the complete portrait in the
central 64dp safe circle. Five densities and conventional fallback icons are
provided. Do not use the preview image as an adaptive foreground layer.
