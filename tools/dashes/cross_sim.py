"""
Cross-sim dashes: one dash for more than one game (the Mercedes AMG GT3 runs in Le Mans Ultimate and iRacing).
docs/cross-sim-dashes.md has the reasons and the evidence for each rule; this file is the rules as code, shared by the
make_*.py scripts and their parity checks.

    python tools/dashes/cross_sim.py audit DASH.json      what a dash reads that only some games have, and what isn't covered

The rules, short:
 1. The game is [DataCorePlugin.CurrentGame] ("LMU", "IRacing", ...). Switch on it (per_game / lmu_or / gate). Never
    switch on whether a property exists: a missing one is null, not an error.
 2. Null poisons conditions: `!(null = 1)` is null and a Visible condition reads null as false. A "take turns" negation
    of a property only LMU has therefore hides its element for good in iRacing. Every game-only property in a condition
    is read as isnull(x, 0) (null_safe).
 3. EngineIgnitionOn / EngineStarted aren't reported by every game: a turning engine counts (engine_running).
 4. A value every game has under another name: per_game(iracing, lmu) in its binding. A value one game doesn't have:
    leave it (null: the element shows its Empty text or hides).
 5. A layout that differs per game: two sets of elements, one with IRACING, the other with NOT_IRACING (gate); the
    designer preview and library picture show the default (LMU) one (PreviewVisible False on the others).
 6. Every rewrite is reversible (lmu_view), so the parity check can still compare the LMU side with the original.
"""
import json, re, sys

GAME = '[DataCorePlugin.CurrentGame]'
# Both gates are written as negations ("take turns" shaped): the plugin's overlay showcase (the demo, fxdash verify), the make
# scripts and the parity check leave conditions of that shape alone. Written plainly (game = 'IRacing') the iRacing parts
# count as an overlay that comes and goes, and the demo flips the whole layout every few seconds.
IRACING = f"ncalc:!({GAME} <> 'IRacing')"
NOT_IRACING = f"ncalc:!({GAME} = 'IRacing')"

FIELDS = ('Visible', 'Bind', 'ColorBind')


# ---------------------------------------------------------------------------------------------------------------------
# Formulas

def per_game(iracing, lmu):
    """`iracing` while the game is iRacing, `lmu` in every other game (the dash was made for LMU)."""
    return f"if({GAME} = 'IRacing', {iracing}, {lmu})"


def lmu_or(lmu, other):
    """`lmu` in LMU, `other` (SimHub's own property) in every other game: for a value LMU needs raw data for."""
    return f"if({GAME} = 'LMU', {lmu}, {other})"


def map_formulas(E, fn, fields=FIELDS):
    """fn(text) -> text over every condition and binding of every element; how many it changed."""
    n = 0
    for e in E:
        for f in fields:
            v = e.get(f)
            if isinstance(v, str):
                w = fn(v)
                if w != v: e[f] = w; n += 1
            elif isinstance(v, list):
                for i, s in enumerate(v):
                    if isinstance(s, str):
                        w = fn(s)
                        if w != s: v[i] = w; n += 1
    return n


_ENGINE = re.compile(r'\[(EngineIgnitionOn|EngineStarted)\](?! or \[Rpms\]>0\))')


def engine_running(E):
    """Rule 3: not every game reports the ignition or the engine as started to SimHub (Mac's iRacing port of the AMG dash found it for iRacing; SimHubFeedMapper does the same for the SimGame feed): a turning engine counts as both.
    Where the game reports them nothing changes: there is no rpm while it's off."""
    return map_formulas(E, lambda s: _ENGINE.sub(r'([\1] or [Rpms]>0)', s) if s.startswith('ncalc:') else s)


def swap(E, lmu, iracing):
    """Rule 4: every formula containing `lmu` (a property token or a whole expression, text as in the dash) gets it as
    per_game(iracing, lmu). Raises if nothing contains it: the dash changed under the table."""
    new = per_game(iracing, lmu)
    hits = map_formulas(E, lambda s: s.replace(lmu, new) if s.startswith('ncalc:') and lmu in s else s)
    if not hits: raise SystemExit(f'cross_sim.swap: no formula contains {lmu[:80]!r}')
    return hits


_RAW = re.compile(r'(?<!isnull\()(\[GameRawData\.[^\]]+\])(?!, 0\))')


def null_safe(E):
    """Rule 2: every raw game property in a condition as isnull(x, 0). In a game without it the condition reads 0, so a
    negation of it holds and what takes turns with it stays; before, null poisoned it and the element vanished."""
    return map_formulas(E, lambda s: _RAW.sub(r'isnull(\1, 0)', s) if s.startswith('ncalc:') else s, fields=('Visible',))


def gate(elements, cond, preview=None):
    """Rule 5: `cond` added to each element's Visible (kept as a list). preview=False hides it in previews, where a
    SimHub formula can't be evaluated (the default look is the other game's)."""
    for e in elements:
        v = e.get('Visible')
        e['Visible'] = ([] if v is None else [v] if isinstance(v, str) else list(v)) + [cond]
        if preview is not None: e['PreviewVisible'] = preview


# ---------------------------------------------------------------------------------------------------------------------
# Undoing it (rule 6): the formula as the LMU original has it, for the parity check

def _split_args(s):
    """The top-level arguments of a call's argument text (quotes and brackets respected)."""
    out, depth, q, cur = [], 0, None, ''
    for ch in s:
        if q:
            cur += ch
            if ch == q: q = None
        elif ch in '\'"': q = ch; cur += ch
        elif ch in '([': depth += 1; cur += ch
        elif ch in ')]': depth -= 1; cur += ch
        elif ch == ',' and depth == 0: out.append(cur.strip()); cur = ''
        else: cur += ch
    out.append(cur.strip())
    return out


def _collapse_if(s, game, keep):
    """if(<GAME> = 'game', a, b) -> a (keep 0: the game's own value) or b (keep 1: every other game's)."""
    marker = f"if({GAME} = '{game}', "
    while True:
        i = s.find(marker)
        if i < 0: return s
        start = i + len('if(')
        j, depth, q = start, 1, None
        while depth:
            ch = s[j]
            if q:
                if ch == q: q = None
            elif ch in '\'"': q = ch
            elif ch == '(': depth += 1
            elif ch == ')': depth -= 1
            j += 1
        args = _split_args(s[start:j - 1])
        assert len(args) == 3, args
        s = s[:i] + args[1 + keep] + s[j:]


def lmu_view(s):
    """A formula as the LMU original has it (the parity check compares this with the SimHub dash)."""
    if not isinstance(s, str) or not s.startswith('ncalc:'): return s
    s = _collapse_if(s, 'IRacing', 1)
    s = _collapse_if(s, 'LMU', 0)
    s = re.sub(r'isnull\((\[GameRawData\.[^\]]+\]), 0\)', r'\1', s)
    s = re.sub(r'\(\[(EngineIgnitionOn|EngineStarted)\] or \[Rpms\]>0\)', r'[\1]', s)
    return s


def is_iracing_gate(c): return c == IRACING
def is_not_iracing_gate(c): return c == NOT_IRACING


# ---------------------------------------------------------------------------------------------------------------------
# LMU tyre temperatures (the one value LMU needs raw data for; the other games have SimHub's)

def tyre_expr_for_wheel(expr):
    """An LMU tyre temperature formula with every mWheels0N naming the wheel its carcass term names. (Redadeg's rear
    left in one widget takes its first inner reading from wheel 1: a copy and paste slip.)"""
    wheels = re.findall(r'mWheels0(\d)\.mTireCarcassTemperature', expr)
    assert len(wheels) == 1, expr
    return re.sub(r'mWheels0\d', f'mWheels0{wheels[0]}', expr)


CORNER = {'1': 'FrontLeft', '2': 'FrontRight', '3': 'RearLeft', '4': 'RearRight'}   # LMU wheels 01-04


# ---------------------------------------------------------------------------------------------------------------------
# Audit

FAMILIES = [   # (what a property path starts with, the game it belongs to)
    ('GameRawData.Telemetry.', 'iRacing'),
    ('GameRawData.SessionData.', 'iRacing'),
    ('GameRawData.Graphics.', 'ACC / AC'), ('GameRawData.Physics.', 'ACC / AC'), ('GameRawData.StaticInfo.', 'ACC / AC'),
    ('GameRawData.CurrentPlayer', 'LMU'), ('GameRawData.PlayerNativeTelemetry.', 'LMU'), ('GameRawData.Data.', 'LMU'),
    ('GameRawData.Scoring', 'LMU'), ('lmuDataPlugin.', 'LMU'),
]


def family(token):
    for start, game in FAMILIES:
        if token.startswith(start): return game
    return 'a game or plugin' if token.startswith('GameRawData.') or ('Plugin.' in token and not token.startswith(('DataCorePlugin.', 'PersistantTrackerPlugin.'))) else None


def audit(dash):
    """What a dash reads that only some games have, and whether each use is covered (gated by the game, null safe)."""
    E = dash['Elements']
    uses, loose, negated, engine = {}, {}, [], 0
    for e in E:
        v = e.get('Visible')
        element_gate = any(c in (IRACING, NOT_IRACING) for c in ([v] if isinstance(v, str) else v or []))   # (the whole element is for one game)
        for f in FIELDS:
            v = e.get(f)
            for s in ([v] if isinstance(v, str) else v or []):
                if not isinstance(s, str) or not s.startswith('ncalc:'): continue
                for t in set(re.findall(r'\[([^\]]+)\]', s)):
                    fam = family(t)
                    if not fam: continue
                    uses.setdefault((fam, t), set()).add(e.get('Name'))
                    # covered when the use sits inside an if(<game> = ...), is read as isnull(x, 0), or is a condition of an element
                    # that is for one game. (Not a binding of such an element: the plugin evaluates every element's formulas, shown
                    # or not, and a missing raw game object makes SimHub log an error for it every 30 s.)
                    # (a binding that is just the property is safe: a missing one reads null; arithmetic on it throws)
                    plain = f == 'Bind' and s[len('ncalc:'):].strip() == f'[{t}]'
                    inside = (element_gate and f == 'Visible') or plain or bool(re.search(re.escape(GAME) + r" = '(?:IRacing|LMU)', ", s))
                    if not inside and f'isnull([{t}], 0)' not in s: loose.setdefault((fam, t), set()).add(e.get('Name'))
                    if f == 'Visible' and f'![{t}]' in s.replace(' ', '') or re.search(r'!\([^()]*\[' + re.escape(t) + r'\]', s) and f'isnull([{t}], 0)' not in s:
                        if not inside: negated.append((e.get('Name'), t))
                if re.search(r'\[(EngineIgnitionOn|EngineStarted)\](?! or \[Rpms\]>0\))', s): engine += 1
    gated = sum(1 for e in E if any(c in (IRACING, NOT_IRACING) for c in ([e.get('Visible')] if isinstance(e.get('Visible'), str) else e.get('Visible') or [])))
    print(f"{dash.get('Name')}: {len(E)} elements, {gated} gated by the game")
    for (fam, t), names in sorted(uses.items()):
        print(f"  {fam:16} {t}  ({len(names)} element{'s' if len(names) != 1 else ''})" + ('' if (fam, t) not in loose else '  <- used outside a game switch'))
    if negated: print('  conditions that hide their element in other games (a negation of a game-only property, not null safe):', sorted(set(negated))[:20])
    if engine: print(f'  {engine} formula(s) read EngineIgnitionOn / EngineStarted bare: not every game reports them (engine_running)')
    return bool(negated or engine)


if __name__ == '__main__':
    if len(sys.argv) == 3 and sys.argv[1] == 'audit':
        sys.exit(1 if audit(json.load(open(sys.argv[2], encoding='utf-8-sig'))) else 0)
    sys.exit(__doc__)
