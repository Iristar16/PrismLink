# SPDX-License-Identifier: GPL-3.0-or-later
from pathlib import Path
import sys, shutil

base = Path(__file__).parent
app = Path(sys.argv[1]) / 'app'
notice = '// Modified by PrismLink on 2026-12-16 for local viewer controls.\n'

def replace(path, pairs):
    source = path.read_text()
    for old, new in pairs:
        if source.count(old) != 1:
            raise ValueError(f'Unexpected source in {path}: {old}')
        source = source.replace(old, new)
    path.write_text(notice + source)

replace(app/'streaming/session.cpp', [
    ('    for (;;) {', '''    extern bool prismDisplayTick(SDL_Window*);
    extern void prismDisplayStop();
    for (;;) {
        if (prismDisplayTick(m_Window)) toggleFullscreen();'''),
    ('SDL_WaitEventTimeout(&event, 1000)', 'SDL_WaitEventTimeout(&event, 40)'),
    ('    SDL_DestroyWindow(m_Window);','    prismDisplayStop();\n    SDL_DestroyWindow(m_Window);')
])
mouse = app/'streaming/input/mouse.cpp'
replace(mouse, [
    (f'{fn}((short)(event->precise{dim} * 120));',
     f'if (short ticks = prismScroll(event->precise{dim}, {i}, SDL_GetTicks())) {fn}(ticks);')
    for i, (dim, fn) in enumerate([('Y','LiSendHighResScrollEvent'),('X','LiSendHighResHScrollEvent')])
])
mouse.write_text('#include "../../PrismScroll.h"\n' + mouse.read_text())
for name in ['PrismControls.mm','PrismScroll.h']:
    shutil.copyfile(base/name, app/name)
with (app/'app.pro').open('a') as f:
    f.write('\n# PrismLink macOS viewer, 2026-12-16\nmacx: SOURCES += PrismControls.mm\n')
