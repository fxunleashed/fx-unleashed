"""FX 24: the plugin's own endurance dash for Le Mans Ultimate (2026-12).

Made to run at 60 updates a second ("FrameRate": 60) and to be read at a glance for hours:
  - everything that moves sits on pure black, so each change is one command (a number with its background, a bar's step);
  - one typeface family for numbers (the screen's bold narrow Arial), a fixed-width one (Consolas Bold) for times, so
    ticking digits never move sideways; captions small, grey, the same everywhere;
  - the plugin's colours (black, the logo's red, off-white) and its slant; colour is only ever state;
  - a fixed core (revs, gear, speed, delta, lap times, the six settings a driver changes) and a panel of four pages for
    the rest: RACE (the cars around you), STINT (fuel, energy, the race clock's progress), TYRES, CAR.

    python tools/dashes/make_fx24.py [OUT.json]

Writes the dash (default: tools/dashes/fx-24.json). Changing the dash = changing this script and running it again.
"""
import base64
import io
import json
import os
import sys

from PIL import Image, ImageDraw

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
OUT = sys.argv[1] if len(sys.argv) > 1 else os.path.join(HERE, 'fx-24.json')

W, H = 790, 460

# ---- the palette: the plugin's own (tools/brand/make_brand.py), and state colours
BLACK = '#000000'
RED = '#FF1F2D'
WHITE = '#EEF0F3'
CAP = '#8A8F99'        # captions
LINE = '#2A2D34'       # hairlines
UNLIT = '#1B1D22'      # an unlit segment, an empty bar
GREEN = '#2EE68A'
AMBER = '#FFB020'
PURPLE = '#C56BFF'
CYAN = '#35C8FF'
BLUE = '#3E86FF'

# ---- fonts (screen font ids; fxdash fonts)
F_CAP = 10      # 16 px, captions
F_SM = 94       # 32 px bold narrow
F_MD = 29       # 64 px bold narrow
F_T41 = 121     # 41 px fixed width (times)
F_T58 = 73      # 58 px fixed width
F_GEAR = 34     # 192 px, digits and D N P R

ND = 'DataCorePlugin.GameData.NewData.'
SC = 'DataCorePlugin.GameRawData.LMUNativeTelemetry.scoring.scoringInfo.'
PLAYER = 'getplayerleaderboardposition(0)'

E = []


def add(**k):
    E.append(k)
    return k


def label(name, x, y, w, text, color=CAP, align='left', font=F_CAP, h=16, **more):
    if font == F_CAP:
        need = 18 * len(text) + 2          # the caption font's widest letters (M, W) are 18 px
        if need > w:
            x -= (need - w) if align == 'right' else (need - w) // 2 if align == 'center' else 0
            w = need
    return add(Type='label', Name=name, X=x, Y=y, W=w, H=h, Text=text, Font=font, Color=color, Align=align, **more)


def value(name, bind, x, y, w, h, font, samples, preview, fmt='0', color=WHITE, align='left', empty='-', **more):
    e = dict(Type='value', Name=name, Bind=bind, X=x, Y=y, W=w, H=h, Font=font, Format=fmt, Color=color, Align=align,
             Samples=samples, PreviewText=preview, Empty=empty)
    e.update(more)
    return add(**e)


def bands(*spec):
    stops = []
    for lo, hi, c in spec:
        stops += [{'Value': lo, 'Color': c}, {'Value': hi, 'Color': c}]
    return stops


def rgb(h):
    return tuple(int(h[i:i + 2], 16) for i in (1, 3, 5))


# ================================================================= the fixed picture (no smoothing: crisp, few colours)
art = Image.new('RGB', (W, H), rgb(BLACK))
d = ImageDraw.Draw(art)


def slant(x, y, w, h, colour, lean=None):
    """A parallelogram leaning like the logo's letters (its top edge `lean` px to the right of its bottom edge)."""
    lean = h // 2 if lean is None else lean
    for r in range(h):
        o = lean - (lean * r) // max(1, h - 1)
        d.line([(x + o, y + r), (x + o + w - 1, y + r)], fill=rgb(colour))


def hline(x0, x1, y, colour=LINE):
    d.line([(x0, y), (x1, y)], fill=rgb(colour))


def vline(x, y0, y1, colour=LINE):
    d.line([(x, y0), (x, y1)], fill=rgb(colour))


# the logo, top left: the plugin's lockup, cut to its three colours
lock = Image.open(os.path.join(ROOT, 'assets', 'brand', 'lockup.png')).convert('RGBA')
LW, LH = 166, 26
lock = lock.resize((LW, LH), Image.LANCZOS)
lp = lock.load()
for yy in range(LH):
    for xx in range(LW):
        r, g, b, a = lp[xx, yy]
        if a < 110:
            continue
        art.putpixel((8 + xx, 15 + yy), rgb(RED) if r > 150 and g < 110 else rgb(WHITE))

# header: a red slant after the logo, hairline under the header
slant(182, 12, 5, 32, RED, 14)
hline(0, W - 1, 60)

# the rev strip's bed
REV_Y, REV_H, REV_N, REV_X0, REV_PITCH, REV_W = 66, 16, 36, 17, 21, 17

# columns: left (timing), centre (gear), right (pages)
LX, LW_ = 10, 262          # left column: x 10..272
CX0, CX1 = 300, 490        # gear column
RX, RW = 516, 268          # right column: x 516..784
MAIN_Y0, MAIN_Y1 = 92, 398

# pedal tracks either side of the gear
for x in (284, 498):
    d.rectangle([x, MAIN_Y0, x + 7, MAIN_Y1 - 1], fill=rgb(UNLIT))

# the gear's frame: two red corners (top left, bottom right), in the logo's slant
for k in range(3):
    hline(CX0, CX0 + 40, MAIN_Y0 + k, RED)
    vline(CX0 + k, MAIN_Y0, MAIN_Y0 + 40, RED)
    hline(CX1 - 40, CX1, 292 - k, RED)
    vline(CX1 - k, 292 - 40, 292, RED)

# left column: hairlines between its blocks
hline(LX, LX + LW_, 192)
hline(LX, LX + LW_, 270)

# right column: the page's title tab (red slant) and a hairline
slant(RX, 92, 96, 20, RED, 10)
hline(RX + 110, RX + RW, 111)

# bottom deck: red line over it, cells
DECK_Y = 404
hline(0, W - 1, DECK_Y - 3, RED)
CELLS = 6
CELL_W = W // CELLS
for k in range(1, CELLS):
    vline(k * CELL_W, DECK_Y + 4, H - 6)

buf = io.BytesIO()
art.save(buf, 'PNG', optimize=True)
IMG = f'fx24-art@{W}x{H}'
add(Type='image', Name='art', X=0, Y=0, W=W, H=H, Image=IMG, MaxColors=4)

# ================================================================= header
value('time left', f'ncalc:timespantoseconds([{ND}SessionTimeLeft])', 204, 16, 164, 42, F_T41, ['88:88:88'], '04:32:10',
      fmt=r'time:hh\:mm\:ss', empty='--:--:--')
label('time left cap', 204, 0, 120, 'TIME LEFT')
label('pos cap', 386, 0, 60, 'POS')
value('pos', 'position', 386, 16, 62, 42, F_T41, ['P88'], 'P7', fmt="'P'0")
label('class cap', 468, 0, 70, 'CLASS')
value('class pos', f'ncalc:driverclassposition({PLAYER})', 468, 16, 62, 42, F_T41, ['P88'], 'P2', fmt="'P'0", color=RED)
label('lap cap', 566, 0, 50, 'LAP')
value('lap', 'lap', 566, 16, 62, 42, F_T41, ['888'], '87')
label('clock cap', 662, 0, 70, 'CLOCK')
value('clock', 'clock', 662, 16, 104, 42, F_T41, ['88:88'], '21:47', fmt='text', color=CAP, empty='--:--')

# ================================================================= rev strip: 36 lights over the top half of the revs
for i in range(REV_N):
    t = 50 + (i + 0.5) * 50 / REV_N
    lit = WHITE if i < 24 else AMBER if i < 31 else RED
    add(Type='rect', Name=f'rev {i}', X=REV_X0 + i * REV_PITCH, Y=REV_Y, W=REV_W, H=REV_H, Color=UNLIT, ColorBind='rpmPercent',
        ColorStops=[{'Value': t - 0.01, 'Color': UNLIT}, {'Value': t, 'Color': lit}])

# ================================================================= centre: pedals, gear, speed
add(Type='bar', Name='throttle', Bind='throttle', Min=0, Max=100, Orientation='vertical', X=498, Y=MAIN_Y0, W=8, H=MAIN_Y1 - MAIN_Y0,
    Color=GREEN, Fill=UNLIT)
add(Type='bar', Name='brake', Bind='brake', Min=0, Max=100, Orientation='vertical', X=284, Y=MAIN_Y0, W=8, H=MAIN_Y1 - MAIN_Y0,
    Color=RED, Fill=UNLIT)
value('gear', 'gearText', CX0 + 6, MAIN_Y0 + 5, CX1 - CX0 - 12, 192, F_GEAR, ['8', 'N', 'R'], '4', fmt='gear', align='center', empty='N')
value('speed', 'speed', CX0 + 30, 296, CX1 - CX0 - 60, 64, F_MD, ['388'], '214', align='center')
label('speed unit', CX0, 361, CX1 - CX0, 'KM/H', align='center')

# ================================================================= left: delta, this lap, last / best / predicted
label('delta cap', LX, 94, 80, 'DELTA')
value('delta', 'delta', LX, 112, 220, 64, F_MD, ['+88.888', '-88.888'], '-0.214', fmt='+0.000;-0.000;0.000', PositiveColor=RED, NegativeColor=GREEN,
      empty='-.--')
add(Type='deltabar', Name='delta bar', Bind='delta', X=LX, Y=180, W=LW_, H=8, Segments=13, Pitch=10, SegmentWidth=8, Range=1.0,
    PositiveColor=RED, NegativeColor=GREEN, SegmentColor=UNLIT)
label('lap time cap', LX, 196, 80, 'THIS LAP')
label('invalid', LX + 150, 196, 112, 'INVALID', color=RED, align='right', Visible='lapInvalid', PreviewVisible=False)
value('this lap', 'currentLapTime', LX, 210, 220, 58, F_T58, ['8:88.888'], '1:17.402', fmt='laptime', empty='-:--.---')
for k, (cap, bind, colour) in enumerate((('LAST', 'lastLapTime', WHITE), ('BEST', 'bestLapTime', PURPLE), ('PRED', 'predictedLap', CYAN))):
    y = 274 + k * 42
    label(f'{cap.lower()} cap', LX, y + 14, 70, cap)
    value(cap.lower(), bind, LX + 98, y, 164, 41, F_T41, ['8:88.888'], ['1:42.318', '1:41.907', '1:42.050'][k], fmt='laptime',
          color=colour, align='right', empty='-:--.---')

# ================================================================= right: four pages
PAGES = ['RACE', 'STINT', 'TYRES', 'CAR']


def on(page):
    return {'Visible': [f'page:{page}']}


for p, name in enumerate(PAGES):
    label(f'page title {name}', RX + 14, 94, 80, name, color=BLACK, **on(p))
    label(f'page count {name}', RX + RW - 50, 94, 50, f'{p + 1}/{len(PAGES)}', align='right', **on(p))

# ---- RACE: two ahead, you, two behind; your stops and stint
ROW0, ROWH = 120, 42
for k in range(5):
    o = k - 2
    y = ROW0 + k * ROWH
    idx = f'{PLAYER}+({o})' if o else PLAYER
    me = o == 0
    cond = ['page:0'] if me else ['page:0', f'ncalc:driveravailable({idx})']
    vis = {'Visible': cond}
    add(Type='rect', Name=f'row {k} class', X=RX, Y=y + 4, W=4, H=32, Color=RED, ColorBind=f'ncalc:drivercarclasscolor({idx})', **vis)
    value(f'row {k} pos', 'position' if me else f'ncalc:driverposition({idx})', RX + 10, y + 4, 34, 32, F_SM, ['88'],
          ['5', '6', '7', '8', '9'][k], align='right', color=WHITE if me else CAP, **vis)
    value(f'row {k} name', f'ncalc:driverinitials({idx})', RX + 54, y + 4, 86, 32, F_SM, ['WWW'], ['RAV', 'MOR', 'YOU', 'TEK', 'DUR'][k],
          fmt='text', color=RED if me else WHITE, empty='', **vis)
    if me:
        label('row me cap', RX + 150, y + 12, 112, 'GAP  S', align='right', **on(0))
    else:
        value(f'row {k} gap', f'ncalc:drivergaptoplayer({idx})', RX + 176, y + 4, 86, 32, F_SM, ['+88.8', '-88.8'],
              ['-14.2', '-3.8', '', '+2.6', '+9.1'][k], fmt='+0.0;-0.0;0.0', align='right', color=AMBER if o < 0 else GREEN, **vis)
label('stops cap', RX, 340, 80, 'STOPS', **on(0))
value('stops', f'ncalc:driverpitcount({PLAYER})', RX, 358, 60, 32, F_SM, ['88'], '3', empty='0', **on(0))
label('stint cap', RX + 100, 340, 100, 'STINT', **on(0))
value('stint laps', f'ncalc:driverlapsdonesincelastpitout({PLAYER})', RX + 100, 358, 70, 32, F_SM, ['888'], '23', empty='0', **on(0))

# ---- STINT: fuel, energy, the race so far
LOWSTOP = bands((-1, 2.99, RED), (3, 5.99, AMBER), (6, 9999, WHITE))
label('fuel cap', RX, 120, 80, 'FUEL L', **on(1))
value('fuel', 'fuel', RX, 138, 140, 64, F_MD, ['188.8'], '62.4', fmt='0.0', **on(1))
label('fuel laps cap', RX + 156, 120, 100, 'LAPS', **on(1))
value('fuel laps', 'fuelRemainingLaps', RX + 156, 138, 112, 64, F_MD, ['88.8'], '18.4', fmt='0.0', ColorBind='fuelRemainingLaps',
      ColorStops=LOWSTOP, **on(1))
add(Type='bar', Name='fuel bar', Bind='fuelPercent', Min=0, Max=100, Orientation='horizontal', X=RX, Y=206, W=RW, H=8, Color=AMBER,
    Fill=UNLIT, **on(1))
label('use cap', RX, 222, 90, 'USE LAST', **on(1))
value('use last', 'fuelLastLap', RX, 240, 80, 32, F_SM, ['8.88'], '3.12', fmt='0.00', **on(1))
label('use now cap', RX + 156, 222, 90, 'NOW', **on(1))
value('use now', 'fuelThisLap', RX + 156, 240, 80, 32, F_SM, ['8.88'], '1.87', fmt='0.00', color=CAP, **on(1))
label('energy cap', RX, 282, 140, 'ENERGY %', **on(1))
value('energy', 'virtualEnergy', RX, 300, 100, 64, F_MD, ['100'], '71', ColorBind='virtualEnergy',
      ColorStops=bands((-1, 9.99, RED), (10, 19.99, AMBER), (20, 101, GREEN)), **on(1))
add(Type='bar', Name='energy bar', Bind='virtualEnergy', Min=0, Max=100, Orientation='horizontal', X=RX + 112, Y=322, W=RW - 112, H=20,
    Color=GREEN, Fill=UNLIT, **on(1))
# race progress, 0..1: LMU's own session clock, else laps done over the laps in the race
PROGRESS = (f'ncalc:if(isnull([{SC}mEndET], 0) > 0, [{SC}mCurrentET] / [{SC}mEndET], '
            f'if(isnull([{ND}TotalLaps], 0) > 0, 1 - [{ND}RemainingLaps] / [{ND}TotalLaps], 0))')
label('race cap', RX, 372, 60, 'RACE', **on(1))
add(Type='bar', Name='race progress', Bind=PROGRESS, Min=0, Max=1, Orientation='horizontal', X=RX + 76, Y=376, W=RW - 76, H=8,
    Color=RED, Fill=UNLIT, **on(1))

# ---- TYRES: temperature (the block's colour), pressure, wear; brakes
TSTOP = bands((-300, 69.9, BLUE), (70, 79.9, CYAN), (80, 99.9, GREEN), (100, 109.9, AMBER), (110, 400, RED))
WSTOP = bands((-1, 24.9, RED), (25, 49.9, AMBER), (50, 101, GREEN))
BSTOP = bands((-300, 199.9, CYAN), (200, 599.9, WHITE), (600, 749.9, AMBER), (750, 2000, RED))
LMU_W = {'FrontLeft': '01', 'FrontRight': '02', 'RearLeft': '03', 'RearRight': '04'}


def tyre_temp(corner):
    w = f'GameRawData.CurrentPlayerTelemetry.mWheels{LMU_W[corner]}.'
    inner = ' + '.join(f'isnull([{w}mTireInnerLayerTemperature0{k}], 0)' for k in (1, 2, 3))
    lmu = f'((({inner}) / 3 + isnull([{w}mTireCarcassTemperature], 0)) / 2) - 273.15'
    return f"ncalc:if([DataCorePlugin.CurrentGame] = 'LMU', {lmu}, [{ND}TyreTemperature{corner}])"


for k, corner in enumerate(('FrontLeft', 'FrontRight', 'RearLeft', 'RearRight')):
    x = RX + (k % 2) * 138
    y = 120 + (k // 2) * 98
    t = tyre_temp(corner)
    add(Type='rect', Name=f'{corner} block', X=x, Y=y, W=130, H=40, Color=GREEN, ColorBind=t, ColorStops=TSTOP, **on(2))
    value(f'{corner} temp', t, x + 4, y + 4, 122, 32, F_SM, ['188'], ['88', '86', '91', '89'][k], align='center', color=BLACK, empty='--',
          **on(2))
    value(f'{corner} psi', f'prop:{ND}TyrePressure{corner}', x, y + 46, 70, 32, F_SM, ['188.8'], ['26.5', '26.7', '26.2', '26.4'][k],
          fmt='0.0', empty='', **on(2))
    value(f'{corner} wear', f'prop:{ND}TyreWear{corner}', x + 78, y + 46, 52, 32, F_SM, ['100'], ['96', '95', '97', '97'][k], align='right',
          ColorBind=f'prop:{ND}TyreWear{corner}', ColorStops=WSTOP, empty='', **on(2))
label('brakes cap', RX, 320, 100, 'BRAKES C', **on(2))
for k, corner in enumerate(('FrontLeft', 'FrontRight', 'RearLeft', 'RearRight')):
    b = f'prop:{ND}BrakeTemperature{corner}'
    value(f'{corner} brake', b, RX + k * 68, 340, 60, 32, F_SM, ['1888'], ['412', '408', '355', '351'][k], ColorBind=b, ColorStops=BSTOP,
          empty='--', **on(2))

# ---- CAR: the settings the deck doesn't show, and temperatures
CARS = (('TC SLIP', 'tcSlip', '0', ['88'], '4', None), ('TC CUT', 'tcCut', '0', ['88'], '3', None),
        ('WATER C', 'waterTemp', '0', ['188'], '92', bands((-50, 104.9, WHITE), (105, 114.9, AMBER), (115, 400, RED))),
        ('OIL C', 'oilTemp', '0', ['188'], '104', bands((-50, 124.9, WHITE), (125, 134.9, AMBER), (135, 400, RED))),
        ('TRACK C', f'prop:{ND}RoadTemperature', '0', ['88'], '31', None), ('AIR C', f'prop:{ND}AirTemperature', '0', ['88'], '24', None),
        ('FUEL %', 'fuelPercent', '0', ['100'], '62', None), ('V MAX', f'prop:{ND}MaxSpeedKmh', '0', ['388'], '312', None))
for k, (cap, bind, fmt, samples, prev, stops) in enumerate(CARS):
    x = RX + (k % 2) * 138
    y = 120 + (k // 2) * 68
    label(f'car {k} cap', x, y, 120, cap, **on(3))
    more = dict(ColorBind=bind, ColorStops=stops) if stops else {}
    value(f'car {k}', bind, x, y + 18, 110, 32, F_SM, samples, prev, fmt=fmt, empty='--', **more, **on(3))

# ================================================================= the deck: six things a driver changes or watches
DECK = (('F LAPS', 'fuelRemainingLaps', '0.0', ['88.8'], '18.4', dict(ColorBind='fuelRemainingLaps', ColorStops=LOWSTOP)),
        ('ENERGY', 'virtualEnergy', '0', ['100'], '71', dict(color=GREEN)),
        ('TC', 'tcLevel', '0', ['88'], '4', dict(color=CYAN)), ('ABS', 'absLevel', '0', ['88'], '3', dict(color=AMBER)),
        ('BIAS', 'brakeBias', '0.0', ['88.8'], '55.5', {}), ('MAP', 'engineMap', '0', ['88'], '2', {}))
for k, (cap, bind, fmt, samples, prev, more) in enumerate(DECK):
    x = k * CELL_W + 12
    label(f'deck {k} cap', x, DECK_Y + 2, CELL_W - 20, cap)
    value(f'deck {k}', bind, x, DECK_Y + 21, 60, 32, F_SM, samples, prev, fmt=fmt, **more)
    if k == 1:
        label('deck energy unit', x + 66, DECK_Y + 34, 24, '%')
# lamps while TC / ABS work (a small square beside the caption: one fill)
add(Type='rect', Name='tc lamp', X=2 * CELL_W + CELL_W - 26, Y=DECK_Y + 5, W=12, H=10, Color=CYAN, Visible='tcActive', PreviewVisible=False)
add(Type='rect', Name='abs lamp', X=3 * CELL_W + CELL_W - 26, Y=DECK_Y + 5, W=12, H=10, Color=AMBER, Visible='absActive', PreviewVisible=False)

# ================================================================= things that come and go
# a car alongside: the screen's edge on that side
add(Type='rect', Name='car left', X=0, Y=MAIN_Y0, W=5, H=MAIN_Y1 - MAIN_Y0, Color=AMBER, Visible='spotterLeft', PreviewVisible=False)
add(Type='rect', Name='car right', X=W - 5, Y=MAIN_Y0, W=5, H=MAIN_Y1 - MAIN_Y0, Color=AMBER, Visible='spotterRight', PreviewVisible=False)
# flags: a strip under the rev lights
for nm, cond, colour in (('yellow', f'ncalc:[{ND}Flag_Yellow] > 0', '#FFD21F'), ('blue', f'ncalc:[{ND}Flag_Blue] > 0', BLUE)):
    add(Type='rect', Name=f'{nm} flag', X=0, Y=85, W=W, H=5, Color=colour, Visible=cond, PreviewVisible=False)
# pit limiter: a red bar under the speed
PIT = 'pitLimiter'
add(Type='rect', Name='pit bar', X=CX0, Y=378, W=CX1 - CX0, H=20, Color=RED, Visible=PIT, PreviewVisible=False)
label('pit text', CX0, 380, CX1 - CX0, 'PIT LIMITER', color=WHITE, align='center', Visible=PIT, PreviewVisible=False)
# a setting changed: its new value in the gear column's foot for two seconds (over the speed, which it covers whole)
for cap, bind, prop, fmt, samples, colour in (('BIAS', 'brakeBias', 'BrakeBias', '0.0', ['88.8'], WHITE), ('TC', 'tcLevel', 'TCLevel', '0', ['88'], CYAN),
                                              ('ABS', 'absLevel', 'ABSLevel', '0', ['88'], AMBER), ('MAP', 'engineMap', 'EngineMap', '0', ['88'], WHITE)):
    cond = f'ncalc:changed(2000, [{prop}])'
    vis = dict(Visible=cond, PreviewVisible=False)
    add(Type='rect', Name=f'{cap} pop edge', X=CX0, Y=294, W=CX1 - CX0, H=84, Color=colour, **vis)
    add(Type='rect', Name=f'{cap} pop', X=CX0 + 2, Y=296, W=CX1 - CX0 - 4, H=80, Color='#101216', **vis)
    label(f'{cap} pop cap', CX0 + 10, 302, 60, cap, color=CAP, **vis)
    value(f'{cap} pop value', bind, CX0 + 70, 304, CX1 - CX0 - 82, 64, F_MD, samples, '55.5', fmt=fmt, color=colour, align='right',
          Background='#101216', **vis)

dash = {
    'Id': 'fx-24',
    'Name': 'FX 24',
    'Author': 'FX Unleashed',
    'Description': 'Endurance dash for Le Mans Ultimate at 60 frames a second: revs, gear, delta and lap times always there, '
                   'four pages for the race around you, the stint (fuel, virtual energy), tyres and the car.',
    'FrameRate': 60,
    'Pages': PAGES,
    'Elements': E,
    'Images': {IMG: base64.b64encode(buf.getvalue()).decode()},
}
with open(OUT, 'w', encoding='utf-8') as f:
    json.dump(dash, f, indent=1)
print(f'{OUT}: {len(E)} elements')
