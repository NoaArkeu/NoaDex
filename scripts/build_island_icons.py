"""Build NoaDex's original woodland SVG icons, without font or package dependencies."""
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1] / 'wwwroot/assets/icons'
ROOT.mkdir(parents=True, exist_ok=True)

# Original paths: warm ink, sage leaves, honey wood and cream paper.
ICONS = {
    'leaf': '<path fill="#91ad65" d="M5 20C1 8 10 3 21 3c1 10-4 19-13 15"/><path d="M3 22 17 8M8 17l-1-6m5 2 5 1"/>',
    'sprout': '<path d="M12 22V11m0 5-5-5m5 2 5-5"/><path fill="#a4bb76" d="M12 13C4 14 2 9 3 5c6-1 10 2 9 8Z"/><path fill="#78995a" d="M12 10c-1-7 4-9 9-8 1 6-3 9-9 8Z"/><path d="m5 21 14-1"/>',
    'journal': '<path fill="#ecd3a1" d="m5 4 14-1 1 19-15 1Z"/><path fill="#94ac70" d="m3 4 4-.3 1 19-4 .3Z"/><path d="m11 17 6-.4m-6 3 4-.2"/><path fill="#a4bb76" d="M11 13c-2-5 0-7 5-7 1 4-1 7-5 7Z"/><path d="m10 14 4-5"/>',
    'chest': '<path fill="#c99b60" d="M3 10h20l-1 12H3Z"/><path fill="#e4bf83" d="M3 10V8c0-7 18-7 19 0v2Z"/><path d="M7 5v16M18 5v16M3 15h19"/><path fill="#f0d68e" d="M10 11h5v6h-5Z"/><path d="M12.5 13v2"/>',
    'exchange': '<path d="M4 9c3-7 13-7 17-1m-1 9c-3 7-13 7-17 1"/><path fill="#b6c98a" d="m16 3 6 6-8 1m-6 13-6-6 8-1"/><path fill="#8faa66" d="M10 15c-1-5 1-7 6-7 1 4-1 7-6 7Z"/><path d="m9 16 5-5"/>',
    'moon': '<path fill="#f2d288" d="M18 3C9 0 1 8 4 16c3 9 15 8 18 0C12 19 8 9 18 3Z"/><path d="m18 6 1-2 1 2 2 1-2 1-1 2-1-2-2-1Z" fill="#a8bb78"/>',
    'sun': '<circle cx="12" cy="12" r="5.3" fill="#edc16d"/><path d="m12 1 .3 3m-.3 16 .3 3M1 12l3 .3m16-.3 3 .3M4 4l2 2m12 12 2 2M4 20l2-2M18 6l2-2"/>',
    'settings': '<path fill="#d6b47a" d="m10 2 4 .3.8 3 2 .9 2.8-1 2 3.5-2 2.2v2.2l2 2.3-2.2 3.4-2.8-1-2 .8-.9 3.2h-4l-.9-3.2-2-.8-2.8 1-2-3.4 2-2.3v-2.2L2 8.9l2-3.5 2.8 1 2-.9Z"/><circle cx="12" cy="12" r="4.5" fill="#f7eccd"/><path fill="#93ac69" d="M10 14c-1-4 1-5 4-5 0 3-1 5-4 5Z"/>',
    'refresh': '<path d="M20 8C16 0 4 3 3 11m1 5c4 8 16 5 17-3"/><path fill="#b1c27d" d="m16 8 6 2-1-7M8 16l-6-2 1 7"/><path d="m5 5 2 2m10 12 2-2"/>',
    'flask': '<path fill="#f8edcf" d="M9 3h6m-5 0v7L4 20c-1 2 0 3 2 3h12c2 0 3-1 2-3l-6-10V3"/><path fill="#b7c986" d="m7 15-3 5c-1 2 0 3 2 3h12c2 0 3-1 2-3l-3-5c-4 2-6-2-10 0Z"/><circle cx="10" cy="18" r="1" fill="#f4d788"/><path d="m13 13 1 .4"/>',
    'search': '<circle cx="10" cy="10" r="7" fill="#f5eccf"/><path fill="#99b475" d="M7 12c-2-4 1-6 5-6 0 4-1 6-5 6Z"/><path d="m7 13 4-5m4 7 7 7"/><path d="m18 18 3 3" stroke="#c89758" stroke-width="4"/>',
    'medal': '<path fill="#91a86d" d="m7 13-3 9 5-2 3 3 2-9m0 0 5 8 1-5 3-2-8-4"/><path fill="#e8c57d" d="m12 2 3 2 4 .5 1 4 2 3-2 3-1 4-4 .5-3 2-3-2-4-.5-1-4-2-3 2-3 1-4 4-.5Z"/><circle cx="12" cy="12" r="5" fill="#f8e2a8"/><path fill="#91ab68" d="M10 15c-2-4 0-6 5-6 0 4-2 6-5 6Z"/>',
    'sparkle': '<path fill="#efcf7e" d="m12 2 3 7 7 3-7 3-3 7-3-7-7-3 7-3Z"/><path fill="#a3ba75" d="m20 1 1 3 3 1-3 1-1 3-1-3-3-1 3-1Z"/>',
    'shield': '<path fill="#94ad70" d="M12 2 3 6c-1 9 2 14 9 17 7-3 10-8 9-17Z"/><path fill="#f0ddb0" d="M12 6 7 8c0 6 1 8 5 11 4-3 5-5 5-11Z"/><path d="m10 14 5-5"/>',
    'palette': '<path fill="#dfb780" d="M12 3C1 1-2 15 7 21c5 3 6-1 7-3 1-3 7 2 8-4 1-5-4-10-10-11Z"/><circle cx="7" cy="8" r="1.7" fill="#90ad68"/><circle cx="13" cy="6" r="1.7" fill="#e7be6d"/><circle cx="18" cy="10" r="1.7" fill="#c8846b"/><circle cx="6" cy="14" r="1.7" fill="#98b7b2"/><path d="m13 18 7-12"/>',
    'gift': '<path fill="#e8c291" d="M4 10h17v12H4Z"/><path fill="#f0d7a8" d="M2 7h21v5H2Z"/><path fill="#9ab276" d="M10 7h5v15h-5Z"/><path fill="#adbf83" d="M12 7C4 8 2 3 6 2c4-1 6 5 6 5Zm0 0c8 1 10-4 6-5-4-1-6 5-6 5Z"/>',
    'swords': '<path fill="#f1e6c5" d="m4 2 4 2 12 15-3 2L4 6Zm16 0-4 2L4 19l3 2L20 6Z"/><path d="m2 17 6 6m8 0 6-6" stroke="#b88b54" stroke-width="3"/><path d="m3 22 2-2m14 0 2 2"/>',
    'orb': '<path fill="#bdafa0" d="M8 20h9l2 3H6Z"/><circle cx="12" cy="11" r="8" fill="#b0c3ad"/><path fill="#f4dea1" d="m12 5 1.5 4.5L18 11l-4.5 1.5L12 17l-1.5-4.5L6 11l4.5-1.5Z"/><path d="m7 6 2-1" stroke="#fff3d6"/>',
    'folder': '<path fill="#d9b277" d="M2 6V4h7l3 3h10v15H2Z"/><path fill="#f1d8a5" d="M2 10h21l-3 12H2Z"/><path d="m7 14 10-.2m-10 4 5-.1"/>',
    'download': '<path fill="#d9b47c" d="m3 13 2 9h14l3-9Z"/><path d="m8 16 1 4m7-4-1 4M3 16h18M12 2v12m-4-4 4 4 4-4"/><path d="M3 13h4m10 0h5"/>',
    'upload': '<path fill="#d9b47c" d="m3 13 2 9h14l3-9Z"/><path d="m8 16 1 4m7-4-1 4M3 16h18M12 14V2m-4 4 4-4 4 4"/><path d="M3 13h4m10 0h5"/>',
    'send': '<path fill="#e8dbac" d="m2 9 21-6-6 20-6-9Z"/><path fill="#a0b77a" d="m11 14 12-11-8 15Z"/><path d="m11 14-1 7 5-3"/>',
    'guide': '<path fill="#f4e6c2" d="M12 6C8 3 4 3 1 5v16c4-2 7-2 11 1 4-3 7-3 11-1V5c-3-2-7-2-11 1Z"/><path d="M12 6v16M5 9l4 1m-4 3 4 1m-4 3 4 1m7-8 4-1m-4 5 4-1"/>',
    'target': '<circle cx="12" cy="12" r="10" fill="#efd5a1"/><circle cx="12" cy="12" r="6.5" fill="#a5bc7d"/><path fill="#fff0c9" d="m16 6-2 8-8 4 3-9Z"/><path d="m9 9 5 5"/>',
    'next': '<path fill="#a8bc7c" d="m4 4 13 8L4 21Z"/><path d="m20 4-.2 17" stroke="#b38b55" stroke-width="3"/>',
    'scroll': '<path fill="#edd7ab" d="M6 2h13c-3 0-3 5-3 5v12c0 4-7 5-9 2H3c3 0 3-4 3-4Z"/><path fill="#d7b47b" d="M6 2C2 2 2 7 6 7m10-3c0-3 7-3 6 3h-6"/><path d="m9 11 4-.2m-4 4h4m-4 4 3-.1"/>',
    'globe': '<circle cx="12" cy="12" r="10" fill="#b8d0c0"/><path fill="#97b378" d="m7 3 5 2-2 4-4 1-3-2m18 1-5 1-2 4 4 2-2 5M3 14l5-1 3 3-2 5-3-1Z"/><path d="M3 11c6 3 12 3 19 0" opacity=".5"/>',
    'warning': '<path fill="#edcc83" d="M10 3c1-2 3-2 4 0l9 17c1 2-1 3-3 3H4c-3 0-4-1-3-3Z"/><path d="m12 8 .2 7m-.2 4h.1" stroke-width="2.4"/>',
    'error': '<path fill="#c98973" d="m8 2 9 1 6 7-2 9-8 4-9-4-3-9Z"/><path d="m8 8 8 8m0-8-8 8" stroke="#fff0d3" stroke-width="2.5"/>',
    'success': '<path fill="#9ab577" d="M3 12C3 3 13 1 22 3c1 10-5 19-13 19-4 0-7-4-6-10Z"/><path d="m7 12 4 4 7-9" stroke="#fff3d4" stroke-width="2.5"/>',
    'hourglass': '<path fill="#f4e9cb" d="M6 3c-1 5 1 7 6 9-5 2-7 5-6 9h12c1-4-1-7-6-9 5-2 7-4 6-9Z"/><path fill="#d9b36c" d="m8 6 8 .2-4 4Zm-2 15c1-3 4-4 6-5 2 1 5 2 6 5Z"/><path d="M4 2h16M4 22h16" stroke-width="2.5"/>',
    'female': '<circle cx="12" cy="8" r="6" fill="#e3b4a3"/><path d="M12 14v9m-4-3h8"/>',
    'male': '<circle cx="9" cy="15" r="6" fill="#adc4b6"/><path d="m13 11 8-8m-6 0h6v6"/>',
    'eye': '<path fill="#d2dfaa" d="M1 12c6-11 16-11 23 0-7 10-17 10-23 0Z"/><circle cx="12" cy="12" r="4.5" fill="#f3db9e"/><circle cx="12" cy="12" r="1.8" fill="#6a5035"/><path d="m5 5-1-2m16 2 1-2"/>',
    'copy': '<path fill="#b3c68a" d="M3 3h13v16H3Z"/><path fill="#f0e2ba" d="m8 6 12 1 1 16-13-1Z"/><path d="m11 11 6 .5m-6 4 6 .4m-6 3 4 .3"/>',
    'grid': '<path fill="#a9bf85" d="m2 3 8-1 1 8H3Zm13-1 7 1-1 7h-7ZM3 14h8l-1 8-8-1Zm11 1 8-1 1 8-8 1Z"/><path d="m5 5 3-.2m9 .2 2 .2M5 18h3m9 0h3" stroke="#f4e5bd"/>',
    'ball': '<circle cx="12" cy="12" r="10" fill="#f6e8c6"/><path fill="#cc9176" d="M2 12a10 10 0 0 1 20 0Z"/><path d="M2 12h20"/><circle cx="12" cy="12" r="3.5" fill="#f8edd2"/><path d="m6 6 2-1" stroke="#f9e6bf"/>',
    'arrow-right': '<path fill="#a4b87c" d="m3 8 10 .3V3l9 9-9 9v-5l-10-.3Z"/>',
    'arrow-left': '<path fill="#a4b87c" d="m21 8-10 .3V3l-9 9 9 9v-5l10-.3Z"/>',
    'external': '<path fill="#e9d1a0" d="M3 7h10v14H3Z"/><path d="M10 14 21 3m-7 0h7v7" stroke="#668448" stroke-width="2.3"/>',
    'chevron': '<path fill="#c5a06a" d="m4 8 8 8 8-8-8 3Z"/>',
    'flower': '<path fill="#f0d795" d="M12 8C4-2 0 10 8 12c-10 6 1 13 4 4 5 11 14 1 4-4 10-5-1-14-4-4Z"/><circle cx="12" cy="12" r="3.5" fill="#9fb77b"/>',
}

ink = 'fill="none" stroke="#665039" stroke-width="1.55" stroke-linecap="round" stroke-linejoin="round"'
symbols = []
for name, paths in ICONS.items():
    # Half-pixel inset keeps the drawn edges inside the viewBox.
    drawing = f'<g {ink} transform="translate(.5 .5) scale(.9583)">{paths}</g>'
    (ROOT / f'{name}.svg').write_text(f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 24 24">{drawing}</svg>\n', encoding='utf-8')
    symbols.append(f'<symbol id="{name}" viewBox="0 0 24 24">{drawing}</symbol>')
(ROOT / 'noadex-icons.svg').write_text('<svg xmlns="http://www.w3.org/2000/svg">' + ''.join(symbols) + '</svg>\n', encoding='utf-8')
print(f'Built {len(ICONS)} original icons and the shared SVG sprite.')
