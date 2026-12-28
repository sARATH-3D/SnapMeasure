# SnapMeasure — Quick User Guide

For SnapMeasure 1.6.1 · [Video (75 s, with sound)](https://github.com/user-attachments/assets/7399f1cb-a8f4-48e8-a7b7-0b6d9da5902b) · [Full feature list](../README.md)

## What SnapMeasure does

SnapMeasure turns anything on your screen into a measured take-off in three steps: **Snap** a picture, **Measure** it in real units, **Send** every value to Excel. It works on a PDF in any viewer, a drawing in AutoCAD or Revit, a web map or a photo, with no import or file conversion.

It is free, needs no account and sends nothing anywhere. Your pictures stay on your PC. It runs on Windows 10 and 11, in English, Korean (한국어), Japanese (日本語), Spanish (Español) or Simplified Chinese (简体中文).

## The editor at a glance

Every capture opens in this window. The numbers match the picture below.

1. **Tools**: measure, count, draw, highlight, text. Hover over an icon to see its name and key.
2. **Top bar**: new capture, open, save, copy, undo, zoom and fit.
3. **Style bar**: colour, line width, fill, text size and arrowheads for the tool you have.
4. **Picture**: click here to measure and mark up. The status bar at the bottom tells you the next click.
5. **Scale**: unit, 1 pixel = …, calibrate and drawing scales.
6. **Measurements & counts**: every value, updated live as you draw.
7. **Copy measurements (for Excel)**: the whole list in one click.

![The SnapMeasure editor with a facade measured: area with cut-out, dimensions, a length, four counts, a cloud and a stamp](editor-guide.png)

## Get started

Install it once, then press `PrtSc` whenever you want to measure something.

1. **Install** from the [Microsoft Store](https://apps.microsoft.com/detail/9pgk12tn6wqj?mode=direct) (search "SnapMeasure"; it updates itself). Or download `SnapMeasure.exe` from [GitHub Releases](https://github.com/sARATH-3D/SnapMeasure/releases) and double-click it: no installer, no admin rights.
2. **Find the tray icon** at the bottom right of the taskbar: a dark square with white corners and an amber arrow. SnapMeasure waits there.
3. **Start with Windows** (optional): right-click the tray icon and tick *Start with Windows*.
4. **If `PrtSc` opens the Windows Snipping Tool**, use `Ctrl+Shift+1` instead, or turn off *Windows Settings → Accessibility → Keyboard → Use the Print screen key to open screen capture*. The link in SnapMeasure's *About* tab opens that page.

## Step 1 — Snap a picture

Press `PrtSc`, drag a box around what you want (or click a window), and the picture opens in the editor.

| To capture | Press |
| --- | --- |
| A region, or click a window | `PrtSc` or `Ctrl+Shift+1` |
| The active window | `Alt+PrtSc` or `Ctrl+Shift+2` |
| The whole screen under the mouse | `Ctrl+PrtSc` or `Ctrl+Shift+3` |
| The same region again | `Shift+PrtSc` or `Ctrl+Shift+4` |
| A long page that scrolls | `Ctrl+Shift+5`, then pick the area. SnapMeasure scrolls and joins the pieces; `Esc` or **Stop** ends it |
| Text only (OCR), copied to the clipboard | `Ctrl+Shift+T` or `Ctrl+Shift+6` |
| The picture already on the clipboard | `Ctrl+Shift+7` |

**PDF drawings:** right-click the tray icon → *Open…* and choose a PDF. Pick the page and the sharpness (100–300 dpi). SnapMeasure keeps the page's real paper size, so the scale can be exact (Step 2).

You can change every key in *Settings → General*.

## Step 2 — Set the scale

Set the scale before you measure, so every value comes out in real units (mm, m, ft) instead of pixels. The **Scale** box sits at the top of the panel on the right (`F4` shows or hides the panel). Pick one of three ways:

- **From a known length (most common):** press `K`, draw over something whose size you know (a dimension line, a door, a grid bay) and type its real length.
- **From the drawing scale:** click *Drawing scales…* and choose 1:N with the sheet size (for example 1:50 on A1) or with the resolution (1:100 at 300 dpi). For a PDF page, *PDF page (exact)* uses the true paper size. Save scales you use often by name.
- **Type it:** choose the unit and enter *1 pixel = …*.

**Check it:** draw a dimension over a second length you know, right-click it → *Check calibration…* and type the real length. You see the difference in %.

Tick *Keep this scale for new captures* when you take several pictures of the same drawing at the same zoom.

## Step 3 — Measure

Pick a tool from the column on the left (or press its key), click the points, and the value appears on the drawing and in the *Measurements & counts* list on the right. A magnifier at the pointer helps you click exactly on the lines.

| Tool | Key | How to use it | You get |
| --- | --- | --- | --- |
| Dimension | `D` | Click the two ends; drag the yellow handle to move the line off the drawing. *Direction* on the style bar: *Horizontal*, *Vertical* or *Auto*, with a third click for the place of the line | D1 = 12.00 m |
| Area | `M` | Click each corner; double-click (or `Enter`) to finish | A1 with area and perimeter |
| Cut-out | `X` | Click the corners of an opening inside an area | Gross, cut-outs and **net** area (a cut-out must stay inside and not overlap another). Right-click a corner or side to remove or add a node |
| Length | `W` | Click along a run (sealant, gasket, coping); double-click to finish | L1 total length |
| Perimeter | `Q` | Click the corners, like an area | P1 perimeter |
| Angle | `G` | Click arm end, corner, other arm end | ∠1 in degrees |
| Radius | `Shift+R` | Click 3 points on a curve | R, Ø and arc length |
| Count | `N` | Click each item; letters with `Shift+N` | Σ1 = 14 nr |
| Coordinates | `I` | First click = origin 0,0 (double-click it to give it other values); then click points. On an elevation: right-click the origin → *Show Z only* | X / Y, Y up like CAD; or Z only |
| Symbol | `Shift+M` | Click, then type or pick a symbol or short text | A mark such as Ø or "Type B-3"; it does not count up |

**Snap to your own lines:** while you draw, a green marker and its name show an endpoint, midpoint, intersection, perpendicular or nearest point on a line you drew earlier, and the quadrant or tangent point of a circle, oval or arc. Hold `Alt` to switch it off.

**Type an exact length:** after the first click, type `1200` (length), `1200<45` (length and angle) or `<45` (angle only) and press `Enter`. The length is in your scale's unit; the angle runs counter-clockwise from the right, as in CAD.

**Two units on a dimension:** pick the *Second unit* and its decimals in the **Scale** box, for example *in*. Then select one or more dimensions and choose *Show* on the style bar: *Main unit* (`300 mm`), *Converted* (`11.81 in`) or *Both units* (`300 mm (11.81 in)`). New dimensions look the same. The list and Excel keep the main unit. Set the scale first: pixels cannot be converted.

**Number markers as 1, 01 or I:** pick `1, 2, 3`, `01, 02, 03` or `I, II, III` next to *Start at* on the style bar, for all number markers of the drawing. The count in the list stays a number.

**Type a rectangle or circle size:** with Rectangle or Oval, click once (don't drag), then type `1200x800` (width x height) or `1200` (a square, or a circle's diameter) and press `Enter`. A rectangle grows from your click toward the mouse; an oval is centred on your click. Without typing, a second click ends the shape.

**Tidy markers:** select two or more, right-click one → *Align markers level* or *upright*; with three or more, *Space markers evenly*. Markers also snap to guides.

**Name what you measure:** double-click the value box (or a dimension, angle, radius or marker) and type a label, for example *Spandrel L01* or *Blind panel*. Your label takes the place of *A1*, *L1* … on the picture; the list keeps both. *Show → Text only* (area, radius, length) shows just your label. To show only your own text in place of the value, tick *Show only this text* where you type it (all measurements but coordinates); the list keeps the measured value. Labels go to Excel with the values.

**Add a node:** double-click a side of a length, perimeter, area or cut-out.

**Resize a circle:** drag any handle of an ellipse, circle or radius shape; the centre stays put.

**Full circle:** drag one end of an arc or radius onto the other. To draw one: click the start, the opposite side, then the start again. `Ctrl+Z` opens it again.

**Fix a point:** press `Esc` to return to Select, then drag any point. `Ctrl+Z` undoes.

### Work on shapes you have drawn

Select a shape with `Esc` and a click, then right-click it.

| To | Do this |
| --- | --- |
| Measure a line, side or circle in one click | Dimension tool (`D`), then click it |
| Dimension a row of points | Dimension tool, right-click → *Chain dimensions*: each one starts where the last ended |
| Select several | Drag a box: to the right = only shapes wholly inside (blue), to the left = also those it touches (green) |
| Move or copy from one exact point to another | *Move from base point* / *Copy from base point*: click the base point, then where it goes, or type a distance |
| Make a parallel copy | *Offset…* and type the distance; negative = inside |
| Cut shapes out of an area | Select the area and the closed shapes inside it → *Subtract inner shapes* |
| Turn a shape parallel to another | Right-click one of its sides → *Align parallel to…*, then click the line to follow; `Shift`+click also moves it onto that line |
| Make it bigger or smaller | *Scale…* and type a percentage, or drag a corner of the dashed box |
| Join the ends of an open line | *Close shape* |
| Protect it | Click the padlock above it, or *Lock shape*: it cannot be moved, resized or deleted |
| Pick a shape under another one | `Alt`+click until you have it, or right-click → *Select* ▸ and choose it from the list |
| See less | *Isolate* ▸ show only the selected shapes, or hide some. `Ctrl+Shift+H` hides or shows all. Saved pictures still include hidden shapes |

### Measure on a photo taken at an angle

1. Choose *Adjust → Correct perspective…*
2. Click the 4 corners of something you know is a rectangle, such as a window: top-left, top-right, bottom-right, bottom-left.
3. Type its real size, for example `900 x 2100 mm`.

The photo becomes flat and the scale is set. Only things on the same flat face as the rectangle (the same wall) measure correctly.

## Step 4 — Mark up

Add notes for colleagues on the same picture; they are saved with it.

| To | Tool | Key |
| --- | --- | --- |
| Point at something | Arrow / Line | `A` / `L` |
| Point at something and write about it | Leader (click the point, click where the text goes, type) | `Shift+A` |
| Write on the picture | Text (drag a box to wrap) | `T` |
| Add a comment with a tail | Speech bubble | `S` |
| Circle a change | Revision cloud | `U` |
| Mark approval | Stamp: Approved, Checked, For construction and 18 more, with the date | `Shift+Z` |
| Colour in an area | Fill (click inside a closed outline) | `Shift+F` |
| Highlight text | Highlighter pen | `Shift+H` |
| Hide private details (share the picture, **not** the `.snapm`) | Pixelate | `B` |
| Leave a note only you see | Note (never printed or saved in the picture) | `O` |
| Copy text out of the picture | Copy text (OCR) | `Shift+T` |
| Keep only part of the picture | Crop (adjustable, `Enter` to apply) | `C` |

The style bar above the picture sets colour, line width, fill, text size and arrowheads. `Alt+1` … `Alt+9` pick a colour quickly.

## Step 5 — Send to Excel and save

One click copies every value; `Ctrl+S` keeps the work.

1. **To Excel:** click *Copy measurements (for Excel)* under the list on the right, then click a cell in Excel and press `Ctrl+V`. You get one row per item with Name, Type, Value, Unit, Perimeter, Gross, Cut-outs, Label, X and Y, plus the counts and notes.
2. **Save:** `Ctrl+S` saves the picture **and** an editable `.snapm` project to *Pictures\SnapMeasure*. Open the `.snapm` later to change any measurement. It keeps the original picture, also under pixelated areas: if you hid something, send only the picture.
3. **Save as another format:** `Ctrl+Shift+S` for PNG, JPG, PDF, TIFF, BMP, GIF or ICO.
4. **Get a drawing back:** the tray menu has *Recent files* and *Reopen closed drawing* (the last 5 not saved as a `.snapm` project, even after *Don't save*). Unsaved drawings that Windows closed, for a restart or an update, stay there for 30 days. Recent files are also under the `▾` beside *Open*.
5. **Share quickly:** with nothing selected, `Ctrl+C` copies the whole picture, ready to paste into an email or Teams.
6. **Keep it in view:** `Ctrl+P` pins the picture on top of other windows while you work.

## Keyboard shortcuts in the editor

| Key | Does |
| --- | --- |
| `Esc` | Drop the selection, back to Select |
| `Ctrl+Z` / `Ctrl+Y` | Undo / redo |
| `Backspace` while drawing | Remove the last point |
| `F3` | SNAP on or off (button in the status bar) |
| `F8` | ORTHO on or off: lines stay level or upright |
| `F12` | Dynamic input on or off: the length and angle box at the pointer |
| `Shift` while drawing | Level or upright only, as in AutoCAD (45° steps for the angle tool; squares and circles for boxes); with ORTHO on, draw freely |
| `Alt` while drawing | No snapping, no magnifier and no text at the pointer |
| Rest the pointer on a point while drawing lines, boxes, outlines or dimensions | Marks it with **+** until the shape is finished: the next points hold in line with it, also along a slanted line |
| Digits and `<`, then `Enter`, while drawing | Exact length and angle |
| `Shift` while dragging a corner of a polygon or area | Keep an edge level or plumb |
| `Home` or `0` | Fit the picture to the window |
| `Ctrl` + mouse wheel | Zoom |
| `Space` + drag | Pan |
| `Space` (short press) | The last tool again; once more = back to Select. An outline you are drawing is finished |
| `Z` | Zoom to a box |
| `Ctrl+K` | Search tools and commands |
| `Ctrl+F` / `Ctrl+H` | Find / replace text in the drawing |
| `Ctrl+I` / `Ctrl+G` | Invert colours / grayscale |
| `Ctrl+Shift+H` | Hide or show all shapes |
| `F4` | Show or hide the scale and measurements panel |
| `Ctrl+R` | Show or hide the rulers (drag from a ruler for a guide) |
| `Ctrl+A`, `Ctrl+D` | Select all, duplicate |
| `Delete` | Delete the selection |
| `Ctrl+C` / `Ctrl+V` | Copy / paste shapes, even into another editor; `Ctrl+V` also pastes copied text or a picture |
| *Adjust* with a pasted picture selected | Changes only that picture (rotate, mirror, border, shadow, torn edge, grayscale, invert) |
| `Ctrl+S` / `Ctrl+Shift+S` | Save / save as |
| `Ctrl+P` | Pin the picture on top |

## Tips, settings and privacy

- **Check the scale first.** Measure one dimension you already know; if it is off, recalibrate with `K` before taking off quantities.
- **Zoom in before you capture.** A sharper picture gives more exact clicks; for PDFs choose 200–300 dpi.
- **Measure over any app without capturing:** the on-screen ruler and protractor (tray menu, or *Add-ons* in the editor) float over PDFs, CAD and browsers. Right-click the ruler → *Calibrate* to read real units.
- **Settings** (gear button, or right-click the tray icon): capture keys, what `PrtSc` does (open the editor, copy, save), save folder and file names, light or dark theme, language (English, Korean, Japanese, Spanish, Chinese), and under *Output*: ask for a name when saving, and remember recent files and closed drawings.
- **Festive icon:** on 36 festival days from around the world the SnapMeasure icon gets a small decoration. *Settings → Festivals* says what is celebrated and where, shows the next festival on other days (`<` and `>` go through all 36), and has the switch to turn the icon off. Click the festival's picture there three times for a small show on the screen; closing Settings (`Esc`) ends it. Dates that follow the moon can differ by a day in your country.
- **Privacy:** no account, no ads, no tracking. Pictures stay on your PC. Copies of the last 5 closed drawings not saved as `.snapm` are kept there too, with the original picture even under pixelated areas; switch this off or clear it in *Settings → Output*. SnapMeasure goes online only when you click *Check for updates*.
- **Help and updates:** [github.com/sARATH-3D/SnapMeasure](https://github.com/sARATH-3D/SnapMeasure). Free and open source under the MIT licence.
