"""Build Android launcher resources from the user-selected Noa avatar (Pillow)."""
from pathlib import Path
from PIL import Image, ImageChops, ImageDraw, ImageFilter

ROOT = Path(__file__).resolve().parents[1]
RES = ROOT / 'android/NoaDex.Android/Resources'
source = Image.open(ROOT / 'android/artwork/noa-avatar-source.png').convert('RGBA')
# The original artwork contains a blue circular portrait on white. Keep that
# portrait, replacing only its outside white margin with a transparent edge.
r, g, b, _ = source.split()
minimum = ImageChops.darker(ImageChops.darker(r, g), b)
maximum = ImageChops.lighter(ImageChops.lighter(r, g), b)
near_white = ImageChops.multiply(minimum.point(lambda v: 255 if v > 235 else 0),
                                ImageChops.subtract(maximum, minimum).point(lambda v: 255 if v < 25 else 0))
# Flood only the outside background, keeping the white collar intact.
ImageDraw.floodfill(near_white, (0, 0), 128, thresh=0)
alpha = near_white.point(lambda v: 0 if v == 128 else 255).filter(ImageFilter.MinFilter(3))
source.putalpha(alpha)
portrait = source.crop((172, 172, 1876, 1876))

background = '#add2f7'
for density, scale in [('mdpi', 1), ('hdpi', 1.5), ('xhdpi', 2), ('xxhdpi', 3), ('xxxhdpi', 4)]:
    folder = RES / ('mipmap-' + density)
    folder.mkdir(parents=True, exist_ok=True)
    # Adaptive icons use a 108dp canvas. The complete portrait stays in the
    # central 64dp safe circle, including the ribbon and lower collar.
    size = round(108 * scale)
    foreground = Image.new('RGBA', (size, size))
    badge = portrait.resize((round(64 * scale),) * 2, Image.Resampling.LANCZOS)
    offset = (size - badge.width) // 2
    foreground.alpha_composite(badge, (offset, offset))
    foreground.save(folder / 'ic_launcher_foreground.png', optimize=True)
    # Fallback for launchers that request a conventional bitmap icon.
    size = round(48 * scale)
    legacy = Image.new('RGBA', (size, size), background)
    badge = portrait.resize((round(size * .9),) * 2, Image.Resampling.LANCZOS)
    offset = (size - badge.width) // 2
    legacy.alpha_composite(badge, (offset, offset))
    legacy.save(folder / 'ic_launcher.png', optimize=True)
    legacy.save(folder / 'ic_launcher_round.png', optimize=True)

folder = RES / 'mipmap-anydpi-v26'
folder.mkdir(parents=True, exist_ok=True)
xml = '''<?xml version="1.0" encoding="utf-8"?>
<adaptive-icon xmlns:android="http://schemas.android.com/apk/res/android">
  <background android:drawable="@color/ic_launcher_background" />
  <foreground android:drawable="@mipmap/ic_launcher_foreground" />
</adaptive-icon>
'''
for name in ['ic_launcher.xml', 'ic_launcher_round.xml']:
    (folder / name).write_text(xml, encoding='utf-8')
folder = RES / 'values'
folder.mkdir(parents=True, exist_ok=True)
(folder / 'launcher_colors.xml').write_text('''<?xml version="1.0" encoding="utf-8"?>
<resources><color name="ic_launcher_background">#ADD2F7</color></resources>
''', encoding='utf-8')

# Large, unmasked preview for release notes and visual review.
preview = Image.new('RGBA', (512, 512), background)
badge = portrait.resize((456, 456), Image.Resampling.LANCZOS)
preview.alpha_composite(badge, (28, 28))
preview.save(ROOT / 'android/artwork/launcher-preview.png', optimize=True)
print('Built adaptive and fallback launcher icons for five densities.')
