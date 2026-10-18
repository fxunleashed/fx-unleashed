# One dash for more than one sim

A SimHub dash is written for one game: its formulas read that game's data. FX Unleashed dashes can run in several sims
by following the game SimHub reports. The Mercedes AMG GT3 dash (`lmgt3-mercedes-amg-gt3`) is the first:
Le Mans Ultimate and iRacing, one file. The dash is Redadeg's (lmu-dashboards.com); the iRacing port is by Mac. This page is what we learnt making it, so the next one is quicker.

The rules as code are in `tools/dashes/cross_sim.py` (used by `tools/dashes/make_mercedes_amg_gt3.py` and its parity
check). `python tools/dashes/cross_sim.py audit DASH.json` lists what a dash reads that only some games have and what
isn't covered yet.

## The recipe

1. **Audit** the dash: which game-only properties does it read (`GameRawData.*`, a game's plugin)? Each is one of:
   a value the other game has under another name (swap), a value only this game has (leave it: it reads nothing in the
   other game), or a whole box of the layout (two sets of elements).
2. **Make every condition safe** where the other game has no data (rule 2).
3. **Swap** the values that have another name, **gate** the parts of the layout that differ.
4. **Check both games**: `fxdash check`, the parity check against the original, the live formula check (below), and a
   copy of the dash with the game forced to the other one (below).
5. Say in the library item's `Games` which games it runs in.

## Rules, with the evidence

**1. The game is `[DataCorePlugin.CurrentGame]`** (`"LMU"` read from SimHub; iRacing's is `"IRacing"`, the `GameName`
`SimHubFeedMapper` switches on). Switch on it; never on whether a property exists. The tyre-temperature switch in
APEX, SLIPSTREAM and NOCTURNE already did: `if([DataCorePlugin.CurrentGame] = 'LMU', <LMU's raw data>, <SimHub's own>)`.
Where the other games have a generic SimHub property, prefer that as the "other" branch; where each game has its own,
`if(game = 'IRacing', iRacing's, LMU's)` (the dash was made for LMU, so every other game falls back to it).

**2. Null poisons conditions.** A property the current game doesn't have is null, not an error. Measured with the plugin's
`/api/eval` on SimHub's own engine (`GET /api/eval?f=ncalc:...`, designer server on, plugin loaded; X = a missing property):

| formula | result |
|---|---|
| `[X]`, `[X]=1`, `[X]>0` | null |
| `!([X]=1)`, `!([X]>0)` | **null** (not true) |
| `![X]` | true |
| `[X]=1 or false`, `true and !([X]=1)`, `if([X]=1, 1, 0)` | null |
| `changed(2000, [X])` | false |
| `isnull([X], 0)=1`, `!(isnull([X], 0)=1)` | false, true |

A `Visible` condition reads null as false. So an element whose "take turns" condition is the negation of an LMU-only
overlay (`!([GameRawData.CurrentPlayer.mPitState]=1)`, which hides the gear while the pit request shows) is hidden **for
good** in a game without that property: the gear digit would never show in iRacing. Every game-only raw property in a condition
reads `isnull(x, 0)` (`cross_sim.null_safe`). The audit lists such negations. (Mac's iRacing port of this dash
had found it and replaced those properties with the constant `0`; `isnull` does the same without a fake value.)

A gated element's formulas still run in the other game (the plugin evaluates every element's formulas, shown or not). A
binding that is just a missing property is fine (it reads null); one that does arithmetic on it
(`[GameRawData.PlayerNativeTelemetry.mVirtualEnergy]*100` in iRacing) makes SimHub's engine throw: it logs `Expression ... has generated an error` and stops that formula for 30 s, again and again.
`/api/eval` doesn't show it (it answers null); the SimHub log does. Guard such a binding with the game switch
(`if(game = 'IRacing', 0, ...)`), and check a dash by running every formula with the raw data missing, in each game, and
reading the log afterwards. Formulas of the original that fail without data in every game (`driverbestlap(1)` with no race) are
not this; leave them.

**3. A turning engine counts as the ignition and the engine started.** `([EngineIgnitionOn] or [Rpms]>0)`,
`([EngineStarted] or [Rpms]>0)` (`cross_sim.engine_running`). Not every game reports them to SimHub; Mac's iRacing port found it for iRacing, and the SimGame feed (`SimHubFeedMapper`) does the same. Where the game reports them nothing
changes: no rpm while the engine is off.

**4. Values under another name**, as the AMG dash reads them:

| shows | LMU | iRacing | seen in the game |
|---|---|---|---|
| headlight icon | `GameRawData.CurrentPlayer.mHeadlights` | `GameRawData.Telemetry.dcHeadlightFlash` | no |
| WET / rain light | `GameRawData.Data.mAvgPathWetness` > 0.39 | `GameRawData.Telemetry.TrackWetness` >= 4 | no |
| TC CUT, TC SLIP | `...PlayerNativeTelemetry.mTCCut`, `mTCSlip` | `...Telemetry.dcTractionControl2`, `dcTractionControl3` | no (TC2 is what the SimGame feed uses) |
| ABS off | `lmuDataPlugin...VM_ANTILOCKBRAKESYSTEMMAP` = "0  (Off)" | `[ABSLevel]=0` | no |
| yellow flag bar | `[Flag_Yellow]` and the sector's `GameRawData.Data.mSectorFlagNN` | `[Flag_Yellow]=1` | no |
| tyre temperatures | `(inner average + carcass) / 2 - 273.15` from `CurrentPlayerTelemetry.mWheelsNN` | `[TyreTemperature<corner>]` | no |
| battery voltage | (none) | `GameRawData.Telemetry.Voltage` | no |

Only in LMU (they read nothing elsewhere, the elements stay empty or hidden): pit state (pit request / cancelled),
wipers, lift and coast, virtual energy. No iRacing data in SimHub for the gearbox temperature: Mac's port shows `-` in its T GEAR box. iRacing property names are the iRacing SDK's own variable names, so a car or build without
one reads null.

**5. A layout that differs is two sets of elements**, one gated `cross_sim.IRACING`, the other `cross_sim.NOT_IRACING`
(`cross_sim.gate`). Both gates are written as negations (`!(game <> 'IRacing')`, `!(game = 'IRacing')`): the overlay
showcase (the demo on the wheel, `fxdash verify`) takes any other condition for an overlay that comes and goes and flips the
layout every few seconds; conditions of this shape it leaves alone. Hide the other game's set in previews
(`PreviewVisible: false`): previews and the library picture show the default (LMU) look. Gated frames are four rectangles
(a box that comes and goes would be a picture in the screen's RAM). Elements that come and go aren't part of the static
picture, and they are drawn in the list's order: a value must come **after** the captions and boxes it sits next to, or
each change of the value draws them over its top rows again (a flash; the AMG's energy value had to move behind its
caption). After gating, run `fxdash verify` (`--overlays`, and `--tiles --demo`) and look for flashes where the gated parts
meet values. (`fit-bands` also nudged that value a pixel: it sees both sets at once.)

**6. Every rewrite can be undone** (`cross_sim.lmu_view`), so the parity check still compares the LMU side with the
original, item by item, and lists what is different on purpose.

## Checking a game you can't run

- **Live formulas**: every new formula through SimHub's real engine, once as is and once with the game name replaced
  by the literal `'IRacing'` (`/api/eval`): no error, and the null cases read as above. It can't see iRacing's own data.
- **A copy with the game forced**: the offline demo always answers `LMU` for `CurrentGame` (`DemoProps`). To draw and verify
  the other layout, make a copy of the dash with `[DataCorePlugin.CurrentGame]` replaced by `'IRacing'` and run
  `fxdash render X --mode demo`, `fxdash check`, `fxdash verify X --overlays` and `fxdash verify X --tiles --demo` on it.
- **Fonts**: `fxdash check` catches a value in a font with no digits or taller than its box; the first iRacing version of the
  AMG dash had one (the battery voltage, font 58: 72 px tall, no glyphs), so run it on anything that comes in.
- **No placeholders**: a fixed `3` for MAP and conditions like `0=1` stand in for data that isn't there. Leave the real
  property (it reads nothing, the box stays empty) or hide the part.

## Open

- The iRacing side is built from Mac's iRacing port of the dash and the checks above; nothing here has been run
  in iRacing by us yet. Property names marked "no" in the table are the ones to look at first when someone does.
- The offline demo and the Demo button always show the LMU look. A `--game` option for `fxdash` and a demo that follows the
  running game would make the other layout testable without a copy.
