# Changelog

## 0.3.0 — 2026-12-28

### New

- The settings window and the meter look like the game's own, in all eight colour themes.
- Click a bar in the meter for that player's top skills, or open Details for every skill and a chart of the fight.
- OLED care: the meter darkens when nothing happens and moves by a pixel a minute against burn-in.
- FPS and ping next to the clock.

### Changed

- WispUI's own party frames are gone, and the marks now live on the game's party list only.
- The cleanse and raise marks frame the whole row and fade to the right like the list itself.
- The mouse ring no longer lags behind the pointer.
- The cast bar shows no mark on casts you can walk through, on mounts and on items.
- Text is sharp in the game's own font, which is the new default.
- The nine bar styles are redrawn, so you can tell them apart.

### Fixed

- The meter missed second hits, heals from attacks and most PvP skills.
- A fight could go missing when the next one started right after it.
- The cleanse and raise marks did not show up on every row.
- The Defaults button did nothing.

## 0.2.1 — 2026-10-28

### New

- A ring round the mouse pointer, so you always find it.
- With Clear Blue set in the game, this window and the meter turn blue to match.

## 0.2.0 — 2026-10-01

### New

- Keep the game's own party list and add the cleanse and raise marks to it.
- Mouseover casting also works on the game's own party list.
- Quick Dispel: a square per party member that lights up when they need a cleanse.
- Click a square to cleanse that member without changing your target.
- The cast bar shows when you can start moving without losing the cast.

### Changed

- A click on a frame selects, a right click opens the game's menu, other buttons do nothing.
- Mouseover casting and Quick Dispel clicks are off in PvP.

## 0.1.1 — 2026-09-25

### Fixed

- A crash when leaving the party frames settings and coming back with the frames turned off.

## 0.1.0 — 2026-09-24

First release.

### New

- Party frames you can size yourself, instead of the game's thin bars.
- The frames use the party order you already set in the game.
- See your frames while you change them, without needing a party.
- Nine looks for the health bar and five for shields.
- Effect icons in three rows: debuffs, yours, and everyone else's.
- Debuffs keep their place until they run out, and new ones line up behind.
- A mark on anyone who needs cleansing, and on anyone being raised.
- A thin ring around the frame of whoever you have targeted.
- Choose which spells go to whoever you point at, one spell at a time.
- A damage meter in the same look, fed by IINACT.
- Different settings for every job, switched over when you change job.
- Send your whole setup to a friend as one line of text.
- Pick your own colour for every job and role.
- Six fonts, three weights, and a folder for your own.

### Changed

- The frames are lighter on your frame rate.

### Fixed

- A rare crash when somebody left the party while you pointed at them.
