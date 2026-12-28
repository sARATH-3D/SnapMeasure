<img src="docs/icon.png" alt="SnapMeasure icon: a capture frame with an amber measuring arrow" width="96" align="right">

# SnapMeasure 1.6.1

Portable screenshot and **quantity takeoff** tool: **dimensions, areas with cut-outs, path lengths, perimeters, angles, counts,
drawing scales**, mark-up (clouds, stamps, text markup, notes), **PDF pages**, **OCR** and **scrolling capture**,
plus an **on-screen ruler and protractor** that float over any app. In English, 한국어 (Korean), 日本語 (Japanese), Español (Spanish) and 简体中文 (Simplified Chinese).
One file, `SnapMeasure.exe` (~1.2 MB). No installer, no admin rights. It runs on any Windows 10/11 PC
(it uses the .NET Framework 4.x, the PDF reader and the text recognition that are built into Windows).
**Download:** install it from the [Microsoft Store](https://apps.microsoft.com/detail/9pgk12tn6wqj?mode=direct) (signed, updates
itself, no "Windows protected your PC" warning), take `SnapMeasure.exe` (or the portable zip) from the [Releases](../../releases)
page, or build it yourself (see below).
Free and open source under the [MIT licence](LICENSE). Made by **sARATH**.

<a href="https://apps.microsoft.com/detail/9pgk12tn6wqj?mode=direct"><img src="https://get.microsoft.com/images/en-us%20dark.svg" alt="Get SnapMeasure from the Microsoft Store" width="200"></a>

[![SnapMeasure in 30 seconds: capture a drawing, set the scale, area minus openings, counts, paste into Excel, and a slanted photo made true to scale](docs/demo.gif)](https://github.com/sARATH-3D/SnapMeasure/releases/tag/v1.6.0)

**Why SnapMeasure?**
* **Measure anything you can see on screen:** a PDF in any viewer, a drawing in AutoCAD or Revit, a web map, a photo. No import, no file conversion.
* **A real takeoff, not just a ruler:** calibrated scales (1:50 on A1, or from a known length), areas with cut-outs (gross, openings, net),
  lengths, perimeters, angles, radius and arc length, counts. **Every value goes to Excel in one click.**
* **Free and light:** no subscription, no account, no ads, no telemetry. One ~1.2 MB exe that runs without installing,
  or the signed Microsoft Store version that updates itself. Paid takeoff software is great for full projects; SnapMeasure is
  for the quick check, the markup for a colleague, and the takeoff from a screenshot.

**See it in 75 seconds:** [the video, with sound](https://github.com/user-attachments/assets/7399f1cb-a8f4-48e8-a7b7-0b6d9da5902b) · **New to SnapMeasure?** Read the [Quick user guide](docs/USER-GUIDE.md).

**What's new in 1.6.1:**

* **Two units on a dimension:** `300 mm (11.81 in)`. Pick the *Second unit* and its decimals in the **Scale** box, then choose *Show* on the style bar: *Main unit*, *Converted* or *Both units*. The list and Excel keep the main unit.
* **Number markers as 1, 01 or I:** pick `1, 2, 3`, `01, 02, 03` or `I, II, III` next to *Start at* on the style bar, for the whole drawing.
* **Closes when Windows asks:** a Store update or a restart no longer leaves SnapMeasure hanging, and after an update SnapMeasure asks Windows to start it again.
* **Unsaved drawings are kept** for 30 days when Windows closes the app: right-click the tray icon → *Reopen closed drawing*. When you cancel a shutdown, the editor stays open.
* **Fixed:** an error when a window closed while its right-click menu was open.

**What's new in 1.6.0:**

* **Lock shape:** click the padlock above a selected shape, or right-click → Lock shape. A locked shape cannot be moved, resized or deleted.
* **Hide all shapes:** Ctrl+Shift+H shows the bare picture. Saving and copying still include the shapes.
* **Scale shape:** right-click → Scale… (percent), or drag a corner of the dashed box (Shift keeps the shape, Alt scales from the centre).
* **Isolate:** right-click → Isolate ▸ *Isolate shapes* (show only the selected ones), *Hide shapes*, *Hide all shapes* or *Show all shapes*. Each can be undone (Ctrl+Z), and what you add or paste meanwhile stays visible.
* **In line with other shapes:** draw a rectangle from one end of a line, and its other corner holds straight under the other end (dashed magenta line), so both have the same length. For the first point, rest the pointer on a point of another shape for a moment: a small **+** marks it, and you can start level with it, straight above or below it, or in the direction of its line, also a slanted one. Rest on it again to take the mark away. The marks stay until the shape is finished. Works for boxes, ovals, clouds, lines, arrows, leaders, polylines, polygons, areas, lengths, cut-outs, angles and dimensions; hold `Alt` to draw freely.
* **`Alt`** held while drawing also hides the magnifier and the text at the pointer, not only the snapping.
* **Horizontal and vertical dimensions:** pick *Direction* on the style bar (under `»` in a narrow window): *Aligned* (two clicks, as before), *Horizontal*, *Vertical* or *Auto*. Except for *Aligned*, a third click says where the line goes. *Auto* works like AutoCAD's `DIM`: pull up or down for horizontal, sideways for vertical, square to the line for aligned.
* **Leader (`Shift+A`):** an arrow with a text. Click the point, click where the text goes, then type. The text can move while the tip stays on its point; *Frame* on the style bar switches the box on or off. An older SnapMeasure shows only the text of a leader, and the straight distance for a horizontal or vertical dimension.
* **Box selection, as in AutoCAD:** drag to the right (blue) for shapes wholly inside the box, to the left (green, dashed) for everything it touches. Locked shapes are left out.
* **Move or copy from a base point:** right-click → *Move from base point* or *Copy from base point* (also in the `Ctrl+K` search). Click the base point, then where it goes, or type a distance such as `1200` or `1200<45` and press `Enter`. *Copy* goes on until `Esc` or a right-click; `Ctrl+Z` takes back one copy at a time.
* **Quick distance (`Shift+D`):** measures between two points and draws nothing: distance, ΔX, ΔY and angle. `Ctrl+C` copies the distance, `Esc` ends.
* **Centre snap:** rectangles, circles, ovals, arcs and closed outlines snap at their centre (`F3`).
* **Mid between 2 points:** `Shift`+right-click while a tool waits for a point, then click the two points. In the middle of a drawing you can also type `m2p` and press `Enter`.
* **`Shift`** held while drawing a line keeps it level or upright, as in AutoCAD (it was 15° steps before).
* **`Space`** takes the last tool again; press it once more to go back to Select. `Space`+drag still pans.
* **Several shapes in one place:** a click on a line takes the line, also under a see-through fill. `Alt`+click takes the next shape below. Right-click → *Select* ▸ (`T`) lists them all, each with its own letter; the one you point at lights up.
* **Measure a shape with one click:** with the Dimension tool, click a line, a side or a circle and its dimension is added. To start a dimension on the middle of a line instead, drag from there or hold Alt.
* **Chain dimensions:** with the Dimension tool, right-click → Chain dimensions. Each one starts where the last ended.
* **Offset:** right-click an area, polygon, line, rectangle, oval, arc, circle, cloud or focus → Offset… for a parallel copy (negative = inside).
* **Subtract:** select an area, polygon or focus and one or more closed shapes inside it → right-click → Subtract inner shapes.
* **Align parallel:** right-click a side of a line, polyline, polygon, area, rectangle or focus → Align parallel to…, then click a line or side of another shape. The shape turns until the two are parallel; `Shift`+click also moves it onto that line.
* **Close shape:** right-click an open polyline, length or perimeter → Close shape joins its last point to the first.
* **Right-click menu:** icons, and new letter keys taken from each command's own name (`L` lock, `S` scale, `O` offset, `D` delete …). Commands that show a Ctrl key have no letter any more. Bring to front, Send to back and their steps are now under *Arrange*.
* **Correct perspective:** Adjust → Correct perspective…, click the 4 corners of a rectangle and type its real size. The photo is made flat and the scale is set. Rectangles and ovals follow the photo as outlines; blur and pixelate become part of the picture, so nothing hidden shows again.
* **Adjust works on a pasted picture:** select it, and rotate, mirror, border, shadow, torn edge, grayscale and invert change only that picture. The menu says *Selected picture*. Border, shadow and grayscale are switches: use them again to switch them off.
* **Simplified Chinese (简体中文):** *Settings → General → Language*.
* **Your own text on any measurement** (dimension, angle, radius, area, length, perimeter): double-click it, type for example *1260 mm* and tick *Show only this text*. The list and Excel keep the measured value.
* **Hints on the bottom bar:** point at SNAP, ORTHO, Magnifier and the others to see their name and shortcut. Correct perspective shows the magnifier too.
* **Festivals of the world:** on 36 festival days, from Lunar New Year and Diwali to Matariki, the SnapMeasure icon gets a small decoration for up to three days. *Settings → Festivals* tells you what is celebrated and where (`<` and `>` go through all 36), and has the switch to turn the icon off. Click the festival's picture there three times for a small show with a greeting: Santa in the snow, the pot that boils over at sunrise, lamps and fireworks. The name of the festival also shows when the mouse rests on the tray icon. It is worked out on your PC (nothing is sent), and your captures and files never change.
* **Fixed:** blur and other focus shapes keep covering the same part (with their openings) when the picture is rotated, mirrored or gets a border, and when you turn the shape itself; small radius and arc measurements far from the picture's top-left corner are exact; long thin rectangles keep their height after Correct perspective;
  an area whose outline crosses itself is marked in the list; Ctrl+S asks before it writes over a project that another window has saved;
  a setting changed in another window is kept when the settings file is locked for a moment;
  an upright on-screen ruler shows its whole readout, and its length commands are exact on scaled screens; the size label of a capture stays visible with two screens;
  *Same as Windows* follows when Windows changes between light and dark (as soon as no SnapMeasure window is open).

**What's new in 1.5.2:**

* **Fewer "not responding" freezes:** while Windows opens or renders a PDF or reads text, SnapMeasure now keeps answering instead of freezing the window. If Windows is really stuck, press Esc to stop waiting (a hint shows after 5 seconds).
* **Scrolling capture stays responsive:** the Stop bar keeps answering while a big page is being compared, so Windows no longer shows "not responding" on a 4K area. Hotkeys and the tray menu wait while a PDF or text call runs.
* **OCR reads long codes:** text such as `Columns-Metal-AJSHS:RS175X75:2920600` beside other words is read in full, not cut to the middle words.
* **Grayscale is a switch:** Adjust → Grayscale (or Ctrl+G) turns the picture gray; use it again to bring the colours back. It is ticked in the menu while the picture is gray.

**What's new in 1.5.1:**

* **Long paths:** pictures, PDFs and projects open and save from folders whose full path is longer than 259 characters (deep network or OneDrive folders).
* **Magnifier button:** a status-bar button turns the magnifier at the pointer on or off. The drawing tools (Line, Arrow, Polyline, Curve, Rectangle, Oval, Polygon, Cloud) have the magnifier now too.
* **One line width:** drawing and measuring tools all start at line width 2 (was 1.5 to 3); styles you saved yourself are kept.
* **Half-pixel guides:** zoomed in to 200% or more, a guide dragged from the ruler can land on half a picture pixel.

**What's new in 1.5.0:**

* **Elevations:** right-click the coordinate origin or a point → *Show Z only*: points show their height Z from the origin
  instead of X / Y. Double-click the origin to give it a level.
* **Typed labels** take the place of the automatic name (A1, L1, R1, C1 …) on the picture; the list keeps both. *Show* (area, radius, length) lists
  *All* first and *None* last; *Text only* leaves just your text. The list on the right keeps the same value. A typed angle label now shows above its angle.
* **Double-click** a side of an area, perimeter or cut-out to add a node; double-click the value box to edit the label.
* **Full circle:** drag one end of an arc or radius onto the other. To draw one: click
  the start, the opposite side, then the start again. `Ctrl+Z` opens it again.
* **Coordinate points:** *Fill* and *Opacity*
  colour the label box, and a copy of the origin becomes an ordinary point.
* **Select similar:** right-click a shape to select every shape of that type; `Ctrl`+click takes one out again.
* **Letter keys in the right-click menu:** press the underlined letter of a command.
* **Snap to the lines you drew:** endpoint, midpoint, nearest, perpendicular, intersection, quadrant and tangent (circles, ovals and arcs), with a marker and its name,
  for Line, Arrow, Dimension, Length, Perimeter, Area and Angle. While drawing, the angle to a touched line is shown.
  `Alt` switches snapping off. Arc, Freehand
  (start and end), Cut-out, Rectangle, Ellipse, Cloud, Polyline, Polygon and the markers snap too; circles, arcs, clouds, freehand strokes and cut-out edges can be
  snapped to (nearest and intersection on curves, plus quadrant and tangent on circles, ovals and arcs).
* **Dynamic input (`F12`):** its status-bar button shows or hides the box at the pointer (length, angle, hints); a number you type still shows.
* **SNAP (`F3`) and ORTHO (`F8`)** icon buttons in the status bar, beside the capture count, as in CAD: ORTHO keeps lines level or upright and `Shift`
  flips it. With `Shift` holding an angle, the angle wins over snapping. *Rulers* and *Keep inside* moved down beside them.
* **Add or remove nodes:** right-click a corner or side of an area, perimeter, polygon or cut-out.
* **Type a length or angle** while drawing, as in CAD: `1200`, `1200<45` or `<45`, then `Enter`. Lengths are in your scale's
  unit; angles run counter-clockwise from the right. Line, Arrow and Dimension also work with two clicks instead of a drag.
* **Type a rectangle or circle size:** click once with Rectangle or Oval, then type `1200x800` (width x height) or `1200`
  (a square, or a circle's diameter) and press `Enter`. The rectangle grows toward the mouse; the oval sits around your click.
  Without typing, a second click ends the shape.
* **Markers** snap to guides. Select several and right-click to line them up (level or upright) or space them evenly.
* **Check calibration:** right-click one dimension or line over a second known length → type it → see the difference in %.
* **Recent files:** in the tray menu and under the `▾` beside *Open*.
* **Reopen closed drawing** (tray menu): editable copies of the last 5 closed drawings that were not saved as a `.snapm`
  project, also after *Don't save*. A copy keeps the original picture, also under pixelated areas. Switch it off or clear it
  in *Settings → Output*.
* If a save was cut off, opening the project offers the newer unfinished copy.
* *Settings → Output* can **ask for a name** the first time you save a drawing (off by default).
* **日本語 (Japanese)** and **Español (Spanish)** interface (*Settings → General → Language*). Both are first translations;
  corrections are welcome.
* Fixed: over CAD programs such as Rhino, the menu after a capture could vanish at once.
* Fixed: if *Save as*, *Print*, saving or copying after a capture is cancelled or fails, the picture now opens in the
  editor instead of being lost.
* Fixed: a cut-out that sticks out of its area or overlaps another is refused (older drawings: *check cut-outs* in the
  list), so the net area is not reduced too much.
* Fixed: where the point separates thousands, `1.200` is refused instead of being read as 1.2; a typed length that can't be
  read places nothing.
* Fixed: a typed name such as `plan.png` no longer saves as `plan.png.png`; more messages are translated.
* Fixed: when Windows restarts or updates, or the Store updates SnapMeasure, an unsaved drawing no longer holds it up with
  "Save your drawing?" (Windows reported that as a hang): the drawing is kept under *Reopen closed drawing*.
* Fixed: with *Keep inside* on, a pasted picture that sticks out over the edge no longer jumps when you drag it.
* Coordinate points can also show no label (*None*); an oval resized from a corner keeps its centre.
* Fonts, menus, timers and pictures are freed properly, so long sessions use less memory.

**What's new in 1.4.3:**

* **Note on hiding details:** a `.snapm` project keeps the original picture, also under pixelated or blurred areas. To
  hide something, share only the PNG, JPG or PDF. If a focus effect cannot be drawn, the picture is not saved or copied,
  and a project saved then shows a plain grey thumbnail.
* **Canvas:** `Ctrl+Plus` / `Ctrl+Minus` plus an arrow key add or remove room on one side only (plain `Ctrl+Plus` / `Ctrl+Minus` still do all four).
  `Enter` zooms to the selected shape (also in the Texts and counts lists); `Home` shows the whole picture again.
* **Texts and notes:** a note takes several lines (`Enter` or `Shift+Enter`; `Ctrl+Enter` = OK) and is called "Not printed". Symbol markers are
  listed under Texts, where you can edit them. `Ctrl+V` pastes text copied in other programs as a text box.
* **Coordinate points** can show name + value, name only, value only or none (the point alone), and have a text size.
* **Opacity:** click the % to type a value; double-click the slider for 100 %. Match properties has a paint-roller icon.
* A bubble can be drawn outside the picture (with the lock on it is hidden there).
* `Shift` while dragging a corner of a polygon, area or line chain keeps an edge level or upright.
* If Windows really refuses `PrtSc` (Snipping Tool has it), SnapMeasure says so once, and the *About* tab keeps a link that
  opens the Windows setting. SnapMeasure cannot change that setting itself; `Ctrl+Shift+1` always works.
* *Open in Paint* now always starts Windows Paint. Several files given to a running SnapMeasure all open.
* *Start with Windows* stays with the copy you set it on while that file exists. To move it to another copy, tick it
  again in that copy.
* Mouse pointers of any size (Windows *Mouse pointer size*) are captured whole. The fill tool refuses a drawing with thousands of open lines
  instead of hanging. A note typed into `SnapMeasure.ini` stays when SnapMeasure saves its settings.
* Windows open faster (the settings file is no longer checked for every text), and Find on many shapes is much quicker.
* Hiding the rulers hides the guides too. Maximizing or restoring the window centres a picture that was shown whole.
* Guides can be undone, and moving one counts as unsaved work. Saving an opened project as a picture still asks to save the project.
* After *Save as* to a project, `Ctrl+S` saves to that new project, and *Save as* on a project suggests `.snapm`.
* A very long scrolling capture stops before it runs out of memory, and says so.
* **Safer saving:** text with unusual characters no longer stops a project from saving; a project with unreadable items is not saved over;
  closing or shutting down Windows after only a crop or rotate now asks to save, and so does closing after *Copy to clipboard*.
* The "Save before closing?" box and other dialogs size themselves for the screen they open on.
* Pasted pictures keep transparency; phone photos open the right way up; *Remember my styles* also keeps areas and angles.
* Fixed: right-click *Paste here* after a browser's *Copy image*; letter markers beyond Z with *Remember my styles*;
  labels starting with `=` in Excel; the ruler and protractor in Korean.
* **Preview pane** (GitHub download): its copy now lives in Program Files. If you had the preview pane on, open
  *Settings → Output* and click the update link (and again after later updates; Windows asks for approval).

**What's new in 1.4.2:**

*If you update from 1.4.1:* `Z` and `Shift+Z` have swapped (`Z` = zoom to area, `Shift+Z` = stamp). `Ctrl+Minus` now removes only
space you added, never part of the picture. The appearance choice *Automatic* is now *Same as Windows*.

* **Fill** (`Shift+F`): click inside an outline drawn with your shapes and lines to fill it. Small gaps are closed; lines in the picture itself don't count.
* **Symbol marker** (`Shift+M`): any symbol or short text, such as Ø, ★ or "Type B-3". It doesn't count up.
* **Search tools** (`Ctrl+K`): type in the box in the top bar to pick any tool or command, like "cloud" or "grayscale"; the tool is selected and shown in the tool column.
* **Find and replace** (`Ctrl+F`, replace `Ctrl+H`): annotation text, labels, values and, if you tick *Picture text*, words in the picture itself (OCR). Results are on two tabs: *Texts* (picture words included) and *Measurements & counts*.
* **Symbol picker** while typing text; text boxes can sit **Top, Middle or Bottom**; dimension values on, above or below the line.
* **Coordinates origin** can have its own values, for example 1250 ; 300 to match a drawing grid.
* `Ctrl+I` invert colours, `Ctrl+G` grayscale.
* Freehand ends **snap** onto shapes and onto their own start; the highlight box has no border by default.
* A pass over every window: Find in dark mode, clearer wording, larger tick boxes at large text sizes.

**What's new in 1.4.1:**
* **PDF pages at the right size:** a PDF page now opens at exactly the sharpness you pick (it could come out larger or smaller on some
  PCs), so *Drawing scale → PDF page (exact)* is right every time.
* **Scrolling capture no longer stops early** in apps whose window tint changes while they scroll (for example Notepad on Windows 11):
  it looks at the text itself, not the background shade, and waits a little longer before it decides the page has ended.
* Quick user guide and a short trailer video (see above).

**What's new in 1.4.0:**
* **Dark mode:** Settings → General → Appearance: Automatic (follows Windows), Light or Dark.
* **AutoCAD's line ends:** 15 arrowhead styles with AutoCAD's names and order (Closed filled, Closed blank, Closed, Dot, Architectural tick,
  Oblique, Open, Open 30, Dot small, Dot blank, Dot small blank, Box, Box filled, Datum triangle, Datum triangle filled) and None.
  A new arrow has the slender **Closed filled** head at its start and nothing at its end, like an AutoCAD leader. Older drawings look the same.
* **12 backgrounds and papers** for a new blank canvas: White, Cream, Light gray, Black, Transparent, Grid, Graph (green), Dot grid,
  Isometric, Lined, Blueprint and Dark grid.
* **Capture counter** in the editor's status bar ("127 captures", kept only on your PC, never sent; switch it off in Settings → General).
  An optional "buy me a coffee" line shows for a few seconds at capture 100, 200 and so on; ✕ ends it for good.
* Capturing over **AutoCAD** no longer closes an open ribbon drop-down or menu before the picture is taken.
* The tray menu shows each item's capture keys when the mouse rests on it. The Ellipse tool icon has no centre mark.

**What's new in 1.3.3:**
* **Focus as a perimeter:** pick *Perimeter* under Shape and click its corners like an area. The **Cut-out** tool (`X`) cuts holes in any focus.
* Focus effects (grayscale, pixelate, spotlight, magnify) also change **pasted pictures**, even where they lie outside the screenshot.
* **Screen colour picker** (`Ctrl+Shift+C`, or the pipette next to the colours): pick any colour on screen, with a magnifier and HEX / RGB.
* The tool column always stays **one column**: on a short window the icons get smaller before it scrolls.
* **New capture** (in the editor) always opens the capture in a new editor and minimizes the current one. **Ceil / Floor** always start unticked.
* After a capture the default is now **Only copy it to the clipboard** (change it in Settings → Capture).
* **Every Focus mode has a border** (thin by default) in the line colour; Magnify keeps its magenta one.
* **Radius → Show**: Diameter, Radius, Arc length, the pairs, and **All** (R, Ø and arc length).
* **Open the clipboard picture in the editor** from anywhere: `Ctrl+Shift+PrtSc` or `Ctrl+Shift+7` (change them in Settings → General).
  With no picture on the clipboard, a message says so. The clipboard is only read, never changed.
  A click on the tray icon opened a new editor with the clipboard picture, or a blank canvas (since 1.4 it captures a region).
  The tray menu is plainer: no key texts (they are in Settings → General and About).
* Top bar: *Keep inside*, *Rulers* and *Add-ons* sit on the right with *Panel*, *Pin* and *Settings*; the style row no longer
  jumps sideways when you pick another tool. The style row is always **one line**: on a narrow window the quick colours fold
  away first (the colour picker stays), then the options that do not fit go behind **»**, so the canvas and rulers never move down.
* One `Esc` drops the selection and goes back to the Select tool.
* Markers: resizing one sizes its whole series. Angle: `Shift` snaps the second arm level or plumb. Arrows have a flat tail.
* The Store version shows its proper icon on the taskbar.

**What's new in 1.3.2** ([full notes](../../releases/tag/v1.3.2)):
* **한국어 (Korean)** interface: Settings → General → Language.
* **.snapm thumbnails in File Explorer**, with the markups drawn on (portable version).
* **Round up / round down** (Ceil / Floor) at the chosen decimals, everywhere a value is shown (both start unticked; a project keeps its own).
* **Radius tool shows the arc length**; **markers can count backwards** (Z → A, 10 → 1); markers and pictures **stretch from their corners**.
* **Resizable side panel**, **colour picker** swatch, **Actual pixels 1:1** and **Rulers** buttons, tool icons **coloured by group**.
* **Focus → Highlight** is the default; the Magnify outline is magenta.
* Fixed: outside pixelate left text readable along the edges; AutoCAD's crosshair showed up in screenshots.
* The editor opens faster (about 290 → 215 ms).

**1.3.1** added Start with Windows, correct sizing when the editor moves between monitors with different scaling, much faster
pan and zoom on large drawings, a Stop button for scrolling capture and hollow polygons ([notes](../../releases/tag/v1.3.1)).

**What's new in 1.3:**
* **Radius / diameter** (`Shift+R`): click 3 points on a curve or circle → R, Ø and the arc length (R1, R2 … in Excel).
  **Show** radius, diameter or both; the label can be moved and resized like an area label.
* **Area and perimeter in one tool** (`M`): **Show** area + perimeter, area only or perimeter only. `Q` opens it set to
  perimeter only (P1, P2 …); cut-outs still work. `W` stays for open lengths. Files from 1.2 open unchanged.
* **Match properties** (`Ctrl+Shift+M`, brush under TOOLS): select a shape, then click other shapes to give them its colours,
  opacity, line width and style, text size and style, line ends and shadow (never its text or points). `Esc` or right-click ends it.
* **Zoom to area** (`Shift+Z` then, `Z` since 1.4.2; button next to *Fit*): drag a box and the view zooms to it.
* **Add-ons ▾** in the top bar opens the on-screen ruler and protractor straight from the editor.
* **Side scrolling:** the tilt / thumb wheel (e.g. Logitech MX) and `Shift`+wheel pan left and right.
* **Arc** (`Shift+L`): a drawing tool – start, a point on the arc, end.
* **Polyline** (`Shift+P`, next to Polygon): an open line through any number of points, with optional arrowheads (tick **Closed** for a polygon).
* **Highlighter pen** (`Shift+H`): a see-through yellow marker you drag over text; hold `Shift` for a straight stroke
  (line width up to 200 for large text).
* **Focus** (`H`, was Highlight): spotlight, grayscale, magnify or pixelate; grayscale and pixelate work **inside or outside** the shape. The yellow marker mode is now the highlighter pen.
  A **Strength** slider sets how much magnify enlarges (×1.5 … ×6) and how coarse pixelate is (4 … 40 px blocks).
* **Tool column in order of work:** Measure (calibrate first), Count, Draw (lines, then shapes), Highlight, Text, Tools.
  It stays one column: on a short window or a large display scale the group titles become thin dividers and the icons get smaller, and if it still
  does not fit, the column scrolls with the mouse wheel.
* **Keep inside** (lock button in the status bar, `Ctrl+L`): drawing, moving, pasting, resizing and turning all stay
  inside the screenshot (or its crop), and the view no longer scrolls past the picture. Nothing is moved: whatever lies outside
  the picture is hidden until you unlock. Off by default; *Settings → General* sets whether new editors start locked.
* **Area tool** (`M`) always measures a closed area; use **Length** (`W`) for an open run.
* **Pin: rotate and mirror** – right-click → *Rotate / mirror*, or `R` / `Shift+R` (rotate right / left), `H` (mirror), `V` (flip).
* **Revision clouds can be rotated** (green knob) when they have no callout. A **polygon or area with a cloud outline** is filled
  right out to its scallops.
* **Strike-out** is as heavy as the letters (heavier for bold), not a hairline.
* **Smoother drawing:** the rulers and the magnifier no longer redraw the whole picture on every mouse move.
* **Marker labels stay on one line:** long numbers (1012) and double letters (BM, ABM) shrink to fit the circle.
* **Safer saving:** pictures and projects are written to a temporary file and swapped in, so a failed save never spoils the old file.
  Unexpected errors are written to `%TEMP%\SnapMeasure-error.log` and the editor stays open so you can save.
* **Magnifier** at the pointer for every measuring tool, and while you drag a point of a measurement, so points land exactly on the lines.
* **Text boxes have 8 handles**: corners and sides resize the box, the text wraps inside and keeps its size.
  **Line width is the frame:** 0 = no frame, any other width draws it. New **U** (underline) and **S** (strike out) buttons.
* **Area and perimeter labels** can be moved (yellow knob) and resized (corner handle); a dotted line joins them to the shape.
* **Handles show which way they stretch** (↔ ↕ ⤡ ⤢).
* **Captured mouse pointer** (Settings → Capture) arrives as a separate picture on top: move it, or press Delete to remove it.
* **Freehand arrowheads** now point along the end of the stroke. **Cloud** line style is offered only for closed shapes.
* **Texts list** in the right panel: every text, speech bubble, cloud callout and stamp in one place. Click a line to select it,
  click again or press `F2` to edit it there (`↵` = new line). **Copy all text** puts them all on the clipboard.
* **Settings → General:** choose your own **capture keys** (two per capture) and the **tool icon size** (small, medium, large).
* **Tidier top row:** *New capture ▾* (blank canvas), *Save ▾* (save as), *Copy ▾* (picture, text, measurements), *Adjust ▾* (rotate,
  mirror, effects), *View ▾* (1:1, rulers) and **Add-ons ▾** (on-screen ruler and protractor). **Panel, Pin and Settings** sit at the right end.
* **Simpler status bar:** one short sentence for the next step.
* **Shadows** fall only under lines and shapes, not under value boxes or labels.
* The **Text markup** tool (`Y`) is gone: use the highlighter pen or a line. Markups in older files still show.
* **Guides are magenta**, so they stand out from blue and cyan drawings. **Focus** always starts as a rectangle.
* **Pin** minimizes the editor; in the pin, `Ctrl+P`, `Esc` or a double-click unpins and brings the editor back.

**What's fixed in 1.2.1** (same features as 1.2):
* A 2-point **open path** and a **custom stamp** are no longer lost or changed when you save or copy-paste them.
* **W** starts a length (open path) and **Q** a closed perimeter, as documented; the live readout shows *Total* for an open path.
* The capture delay no longer freezes SnapMeasure while it counts down.
* A busy clipboard (another program holding it) shows a message instead of an error – also for copy picture, copy text and copy measurements in the editor.
* Settings are saved safely when several SnapMeasure windows are open; *Open folder* works with a folder ending in `\`.
* The magnifier stays on screen in corners and near the edge when monitors have different sizes.
* Long sessions use less memory: undo pictures, fonts, menu icons, effect caches and PDF / text-recognition resources are freed when no longer needed.
* **New app icon:** white capture-frame corners with an amber measuring arrow on a dark rounded square
  (ruler ticks on the larger sizes). Look for it in the system tray.

**What's new in 1.2:**
* **Settings window** with three tabs: **Capture** (what PrtSc does – open the editor, only copy, only save, or copy + save;
  mouse pointer; camera sound; notifications; magnifier; delay; editor window matches the capture size), **Output** and **About** (version, GitHub, check for updates, shortcuts).
* **Coordinates** (`I`): the first click sets the origin 0,0; every point then shows X / Y with **Y up, like CAD**.
  Drag the origin (or right-click a point → *Make this point the origin*) and every value updates. X and Y go to Excel.
* **Line styles** for all outlines: solid, dashed, dotted, dash-dot, long dash and **cloud** (scalloped rectangles, ellipses, polygons).
* **Revision cloud callouts:** a **revision triangle** with a number, or a **text box**, on a leader. Drag the yellow handle to move it.
* **Stamps:** type straight onto the stamp (no pop-up) and more stamp types (Draft, Final, For comment, For construction,
  Not approved, Checked, As built, Confidential, Void, Expired, Sold … 21 in all, plus Custom) with a **date format** choice
  (2026-11-19, 19/11/2026, 11/19/2026, long date, or no date).
* **Text:** drag a **text box** to set its width (the text wraps), side handles to resize it, an optional **frame** in the line
  colour and width, and **Esc keeps your text**.
* **Length / perimeter** is open by default; tick **Closed** for a perimeter.
* **Freehand** can have arrowheads (any of the 10 line ends).
* **Highlight** now includes **Pixelate**, and every highlight can be a rectangle, ellipse, triangle, diamond or rounded box.
* **Status bar guide:** tells you the next step for the tool you have (step 1, step 2 …) and what you can do with the selection.
* **Closing:** clear buttons – *Save…*, *Close without saving*, *Keep editing*.
* **Tool bar** grouped under headings: Measure, Count, Mark-up, Text, Tools.

**What came in 1.1:**
* **Quantities:** area **minus cut-outs** (gross / cut-outs / net), **path length** (sealant runs, gaskets), **perimeter**,
  **counts** per marker series, and **labels** on every measurement. *Copy measurements* puts all of it into Excel.
* **Drawing scales:** 1:50 on an A1 sheet, 1:100 at 300 dpi, the exact size of a PDF page, or scales you save yourself.
* **Open PDF pages** directly (Windows' own PDF reader) – the paper size makes the scale exact.
* **Mark-up:** 10 line ends for arrows, lines and dimensions (right-click), **revision cloud**, **stamps**
  (Approved / Revise / For information / Rejected / custom, with date), **text markup** (underline, strike out, highlight –
  snaps to the words), and **notes** that are shown in the editor but never printed.
* **OCR:** copy text out of a picture or straight off the screen (`Ctrl+Shift+T` or `Ctrl+Shift+6`).
* **Scrolling capture** of long pages (`Ctrl+Shift+5`).
* **Share with a friend** in the About window: copies a line with the Store link, to paste in a chat or email. Nothing is sent by SnapMeasure.
* **Check for updates** in the About window (only when you click it).
* Fixes from 1.0.1: right-sized icons, text and menus on every monitor (mixed 100 % / 200 % screens);
  the ruler's *Set scale* box opens beside the ruler, and its right-click menu also works straight after a drag.

**Highlights:**
* Measuring: dimensions, areas with cut-outs, path length, perimeter, 3-point angle, counts, scale calibration and presets,
  rulers & guides, Excel export with labels.
* Annotating: a style bar above the canvas, arrows and lines with 10 end styles, text, speech bubbles, clouds, stamps,
  text markup, notes, markers, highlights, pixelate, and pasted pictures.
* Helpers: adjustable crop, a blank canvas, a pin you can resize and crop, and an on-screen ruler (calibratable) and protractor.
* **Ctrl+S** saves the picture **and** an editable `.snapm` project, named like Greenshot after the app you captured
  (e.g. `2026-11-18 11_34_09-Autodesk AutoCAD LT 2026 - [plan.dwg].png`).
  The folder, file name pattern, format and quality are under **Settings**.
* Export formats: **PNG, JPG, BMP, GIF, TIFF, PDF, ICO**, plus `.snapm` (stays editable).

## Run it
Double-click `SnapMeasure.exe`. It sits in the system tray (bottom-right).
Settings are saved in `SnapMeasure.ini` **next to the exe**, so you can carry it on a USB stick.
To have it ready after every restart, tick **Start with Windows** in the tray menu (right-click the tray icon).
In the Store version Windows asks once; you can also switch it in *Windows Settings → Apps → Startup*.

| Capture | Keys |
|---|---|
| Region, or click a window | `PrtSc` or `Ctrl+Shift+1` (or left-click the tray icon) |
| Active window | `Alt+PrtSc` or `Ctrl+Shift+2` |
| Screen under mouse | `Ctrl+PrtSc` or `Ctrl+Shift+3` |
| Last region again | `Shift+PrtSc` or `Ctrl+Shift+4` |
| **Scrolling capture** (long page): pick the area, SnapMeasure scrolls it and joins the pieces. Move the mouse to pause; **Stop** (bar under the area) or `Esc` finishes | `Ctrl+Shift+5` |
| **Capture text (OCR)**: pick an area, its text goes to the clipboard | `Ctrl+Shift+T` or `Ctrl+Shift+6` |
| **Open the clipboard picture** in a new editor (a message if there is none) | `Ctrl+Shift+PrtSc` or `Ctrl+Shift+7` |

While picking a region: the arrow keys move the pointer 1 px (`Shift` = 10 px), `Enter` takes all screens, `Esc` or right-click cancels.

These are the default keys. Choose your own in **Settings → General** (click a box and press the keys; two per capture).

**PDF drawings:** *Open…* (editor or tray) also opens PDFs. Pick the page and the sharpness (100–300 dpi);
SnapMeasure remembers the page's real paper size, so *Drawing scale → PDF page (exact)* gives the right scale straight away.

If Windows Snipping Tool owns `PrtSc`, SnapMeasure says so at start-up. Use the `Ctrl+Shift` keys or your own keys instead,
or turn off *Settings → Accessibility → Keyboard → "Use the Print screen key to open screen capture"*.

## On-screen ruler & protractor (work over any app: PDF, CAD, browser …)
Open them from the tray menu or **Add-ons ▾ → On-screen ruler / On-screen protractor** in the editor's top bar.
* **Calibrate the ruler to real units:** put the red circle on one end of a known dimension (e.g. a 160 mm CAD dimension)
  and drag the **red marker** to the other end. Then right-click → *Calibrate: red marker = real length…* and type the length.
  The ticks and the readout switch to mm, cm, m, in or ft, and the scale is remembered.
  Right-click also has *Set scale (1 px = …)* and *Reset to pixels*.
* **Ruler:** drag it to move it. Drag the **green knob** to rotate it about the red pivot; `Shift` gives 15° steps.
  The mouse wheel turns it 1° at a time (`Ctrl` = 0.1°). Drag the far end to change the length.
  It always shows its angle and its length in px. Right-click for 0° / 90°, *Set angle…* and preset lengths.
* **Protractor:** drag the **blue** and **red** knobs onto the two edges you want to measure.
  It shows the angle between them plus the inside and other-side angles. Drag anywhere else to move it; the mouse wheel changes its size.
* The arrow keys nudge either tool and `Esc` closes it. In the tray menu, *Close rulers & protractors* closes them all.

## Editor tools
| Tool | Key | What it does |
|---|---|---|
| Dimension | `D` | CAD-style dimension: solid arrowheads that grow with the line width, end ticks, and the value **in the middle of the line**. **Direction:** aligned, horizontal, vertical or auto. Drag the yellow handle to offset it. Double-click to add a prefix or your own text. **Show:** the main unit, converted to a second unit (picked in the Scale box), or both: `300 mm (11.81 in)`. |
| Quick distance | `Shift+D` | Measures between two points and draws nothing: distance, ΔX, ΔY and angle. `Ctrl+C` copies the distance |
| Area / perimeter | `M` | Click corners → label with area + perimeter, area only, perimeter only or none (**Show** on the style bar) (A1, A2 …). Always closed. |
| Cut-out | `X` | Click the corners of an opening **inside an area** → it is subtracted: the label shows gross, cut-outs and **net** area. Inside a **polygon** it makes a hollow (e.g. a hollow steel section). |
| Path length | `W` | Click points along a run (sealant, gasket, coping) → total length (L1, L2 …). Tick **Closed** for a closed perimeter. |
| Perimeter | `Q` | The area tool set to perimeter only (P1, P2 …) |
| Coordinates | `I` | The first click sets the origin 0,0; every point after it shows X / Y (**Y up, like CAD**). Drag the origin, or right-click a point → *Make this point the origin*, and every value updates. X and Y go to Excel. |
| Angle | `G` | **3 points:** end of the first arm → vertex → end of the second arm. Shows the angle (∠1, ∠2 …); also listed under Measurements. Hold `Shift` to snap an arm horizontal, vertical or to 45° steps. |
| Radius / diameter | `Shift+R` | **3 points** on a curve or circle edge → R, Ø and arc length (R1, R2 …), with a centre mark. **Show** R, Ø or both; the label can be moved. Listed under Measurements and in Excel. |
| Calibrate | `K` | Draw over a known length, type its real size → sets the scale factor |
| Number marker | `N` | 1, 2, 3 …, 01, 02, 03 … or I, II, III … renumbers itself when one is deleted – **the count is listed** (Σ1 = 14 nr) |
| Letter marker | `Shift+N` | A, B, C … Z, AA, AB … is **its own series**, separate from the numbers, also counted |
| Polygon | `P` | Any number of edges, with fill colour and opacity. |
| Polyline | `Shift+P` | Open line through any number of points; arrowheads optional. Tick **Closed** to make it a polygon. |
| Focus | `H` | Spotlight, grayscale, magnify, **pixelate** (`B`) – grayscale and pixelate inside or outside, **Strength** slider for magnify (×1.5 … ×6) and pixelate (4 … 40 px) – as a rectangle (always the start), ellipse, triangle, diamond, rounded box or a **perimeter** (click its corners like an area). The **Cut-out** tool (`X`) cuts holes in a focus, like openings in an area. Every effect also works on **pasted pictures**, also where they lie outside the screenshot. |
| Highlighter pen | `Shift+H` | Drag over text like a marker pen: see-through yellow, square ends. `Shift` = straight stroke. Colour, width and opacity on the style bar. |
| Rectangle / Ellipse | `R` `E` | Fill and line colour, each with its own opacity. The centre mark snaps to points. An ellipse or circle resizes about its centre, as a radius shape does. |
| Revision cloud | `U` | Drag a cloud around a change; the line width sets the size of the scallops. **Callout:** none, revision triangle (number) or text box, on a leader |
| Line / Arrow / Freehand | `L` `A` `F` | **10 line ends** (none, filled / open / hollow arrow, slash, tick, dot, circle, diamond, square) for the start and the end |
| Leader | `Shift+A` | An arrow with a text: click the point, click where the text goes, then type. Drag the yellow handles to move the tip or to change the length of the level line; **Frame** on or off on the style bar |
| Arc | `Shift+L` | 3 points: start, a point on the arc, end |
| Text | `T` | Click and type, or **drag a box** (the text wraps; the **8 handles** resize the box). Bold, italic, underline, strike out and alignment on the style bar; **line width = frame** (0 = none). `Esc` keeps the text. Every text is also listed under **Texts** on the right, where you can edit it. |
| Speech bubble | `S` | Drag or click, then type. Bold / italic / alignment as for Text. Drag the yellow handle to point the tail. |
| Stamp | `Shift+Z` | Click to place APPROVED, REVISE, FOR INFORMATION, REJECTED, DRAFT, FINAL, FOR COMMENT, FOR CONSTRUCTION, NOT APPROVED, CHECKED, AS BUILT, CONFIDENTIAL, VOID, EXPIRED, SOLD, TOP SECRET … or your own words, with the date in the format you pick on the style bar. **Double-click and type straight onto it.** |
| Symbol marker | `Shift+M` | Click, then type or pick a symbol or short text (up to 12 characters). A circle for 1–2 characters, a pill for more. It doesn't count up. |
| Fill | `Shift+F` | Click inside an outline drawn with your shapes and lines to fill it, on or off the picture. Only annotations bound the fill; lines in the picture don't count. Cut-outs stay open, a revision cloud is filled to its scallops, loose line ends are ignored and small gaps are closed. |
| Search tools and commands | `Ctrl+K` | Type part of a name in the top-bar box, pick with `↑` `↓` and `Enter`. The last row searches the drawing's text instead. In a narrow window the box is behind the magnifier button. |
| Find and replace | `Ctrl+F`, `Ctrl+H` | `Ctrl+F` finds, `Ctrl+H` opens with Replace unfolded. Tick **Match case**, **Whole words** or **Picture text** (words inside the picture, by OCR); matches are on two tabs, *Texts* (picture words included) and *Measurements & counts*; `<` `>` step through them; *More options* has accents, and labels and values. **Replace all** is one undo step. |
| Note | `O` | A sticky note shown in the editor only – **left out of saved, copied and pinned pictures** (listed in the Excel export) |
| Copy text (OCR) | `Shift+T` | Drag over text to copy it; a click copies all the text. The **Copy text** button copies the whole picture. |
| Pixelate | `B` | Hide sensitive information (the `.snapm` keeps the original: share only the picture) |
| Crop | `C` | **Adjustable crop** (see below) |

**Line ends:** right-click a line, arrow or dimension → *Start head* / *End head* (with pictures), or *Flip* to swap the two ends.
The same choices are on the style bar.

**Labels and counts:** double-click a measurement to label it (e.g. *Spandrel L01*; on areas and lengths, double-click the value
box, since a side adds a node), or a marker to say what its series counts (e.g. *Blind panel*). Double-clicking a row in the list on the right does the same.
*Copy measurements (for Excel)* gives one row per item: Name, Type, Value, Unit, Perimeter, Gross, Cut-outs, Label, X, Y –
including the marker counts and the notes.

**Markers:** *Start at* (style bar) continues a series. Changing the colour, size or shadow of one marker – on the style bar,
by dragging its corner or with *Match properties* – changes **every marker in that series**, and new markers look the same.

**Style bar** (right above the canvas): line colour, opacity and width; fill colour and opacity; text size; B / I; alignment buttons (left / centre / right, and top / middle / bottom for text boxes);
start / end line ends; highlight, text-markup and stamp type; marker *Start at*; shadow; and a quick palette.
In the palette, click a colour for the line and right-click it for the fill.
**View ▾ → Scale & measurements panel** (or `F4`) shows or hides the panel on the right: scale, measurements & counts, and texts.

**Colour keys:**
* `Alt+L` = pick the line colour, `Alt+F` = pick the fill colour.
* `Ctrl+Shift+C` (or the pipette swatch) = **screen colour picker**: pick a colour anywhere on any screen with a magnifier and live
  HEX / RGB. Click = line colour, right-click = fill colour; the HEX code is copied. Arrow keys nudge 1 px, `Esc` cancels.
* `Alt+1`…`Alt+9` = line colour from the palette (red, orange, yellow, green, blue, purple, black, white, grey).
* `Alt+Shift+1`…`9` = the same colours for the fill. `Alt+Shift+0` = no fill.

**Text and pictures:** `Ctrl+V` pastes text copied in another program as a text box, or a copied picture (or image file) onto the canvas. Holding `Shift` while dragging a corner of a polygon, area or line chain keeps an edge level or upright. You can also drag image files onto the editor.
Drag it to move it, drag a corner to scale it (proportions are kept; `Shift` = free), or use the green knob to rotate it.
*Fill opacity* sets how see-through the picture is.

**Blank canvas:** the **Blank** button or the tray menu opens a new canvas: screen size, Full HD, A4 or custom,
on white, grid paper, transparent or black.

## Selecting, copy / paste and draw order
* Click to select. **Shift+click** or **drag a box** selects several shapes; `Ctrl+A` selects all.
* **Alt+click** takes the next shape below, then the top one again. Right-click → *Select* ▸ lists every shape under the pointer.
* **Right-click** gives Cut, Copy, Paste here, Duplicate, Delete, Arrange ▸ (Bring to front, Bring forward, Send backward, Send to back),
  Select all, Remove crop and Clear guides. Press the underlined letter of a command to choose it.
* `Ctrl+C` / `Ctrl+X` / `Ctrl+V` copy, cut and paste **shapes**, even into another editor window. `Ctrl+D` duplicates.
  With nothing selected, `Ctrl+C` copies the whole image.
* Draw order: `Ctrl+]` brings a shape forward, `Ctrl+[` sends it backward. Add `Shift` for front / back.
* Drag the **green knob** to rotate, the 8 white handles to resize, or the **centre mark** to move by the centre.

## Crop (adjustable)
Press `C` and drag the area to keep. Drag the handles or the frame to adjust it, and press `Enter` when done.
Anything outside the crop is hidden and is not saved in the image. Pick Crop again at any time to change it.
To undo it, press `Ctrl+Z`; to remove it, press `Delete` in Crop mode or right-click → *Remove crop*.
Border, drop shadow and torn edge apply to the cropped picture.

## Rulers & guides
Rulers run along the top and left. They read in your scale units (px, mm, m …), and a red mark follows the mouse.
**Drag from a ruler** to place a guide; points and markers snap to guides.
Guides are magenta. Drag a guide to move it, or drag it back onto the ruler to delete it. `Ctrl+R` or **View ▾ → Rulers** shows or hides the rulers.

## Image menus and view
* **Rotate:** right / left 90°, mirror horizontal / vertical. Annotations, the crop and measurements follow.
* **Effects:** border, drop shadow, torn edge, grayscale (`Ctrl+G`) and invert (`Ctrl+I`); `Ctrl+Z` to undo.
* `Home` (or `0`, or double-click the middle mouse button) fits and centres the image. `Ctrl+wheel` zooms; `Space`+drag pans; a short press of `Space` takes the last tool again, or goes back to Select; `Z` zooms to a box; `Shift`+wheel or the side wheel scrolls sideways.

**Scale:** set the unit and *1 pixel = …* in the right panel, calibrate from a known length (`K`), or use
**Drawing scale…**: 1:N with the picture's resolution (e.g. 1:100 at 300 dpi), the sheet it shows (e.g. 1:50 on A1 landscape),
or the exact size of a PDF page. Scales you use often can be saved by name and picked again.
The **Measurements & counts** list → *Copy measurements* pastes straight into Excel.

**Save:** `Ctrl+S` saves to *Pictures\SnapMeasure* (or the folder you choose in **Settings**). `Ctrl+Shift+S` saves as PNG, JPG, BMP, GIF, TIFF, PDF or ICO,
or as **.snapm**, which stays fully editable and keeps the crop and guides.
Tick *Ask for a name* in *Settings → Output* to name each drawing at its first `Ctrl+S`.

**Pin** (`Ctrl+P`) keeps a copy of the image on top of other windows. You can:
* drag its edges or corners to resize it (it keeps its proportions);
* press `C` (or right-click → *Crop*) and drag the part to keep; right-click → *Undo crop* brings the rest back;
* rotate it 90° (`R`, `Shift+R`) or 180°, mirror it (`H`) or flip it upside down (`V`) – also under right-click → *Rotate / mirror*;
* set the size from 25 % to 200 %, change the opacity, and copy it.

## Security
* Project files and clipboard data are treated as untrusted:
  * no DTDs or external entities are read (XXE-safe);
  * damaged or unknown shapes are skipped;
  * numbers are range-checked;
  * images over 30 000 px or 250 MP are refused.
* DLLs are loaded only from System32, never from the exe's folder (DLL planting).
  The build uses ASLR (high-entropy), DEP and an asInvoker manifest, so no admin rights are needed.
* No telemetry and no installer. The only time SnapMeasure goes online is when you click *Check for updates* in the About window
  (it asks GitHub for the latest release number). Settings are kept in the exe folder (or `%APPDATA%\SnapMeasure` when that folder
  is read-only) and pictures in the save folder you choose; [PRIVACY.md](PRIVACY.md) lists every other file it writes on your PC.
* Editable copies of the last 5 closed drawings not saved as `.snapm` are kept in `%LOCALAPPDATA%\SnapMeasure\Closed drawings`, for
  *Reopen closed drawing*; unsaved drawings that Windows closed (a restart, an update) stay 30 days. They hold the original picture, also under pixelated areas. Switch this off or clear it in
  *Settings → Output*.
* PDF pages and text recognition use the components built into Windows 10/11; nothing is downloaded.

## Greenshot weak spots and what SnapMeasure does instead
| Greenshot | SnapMeasure |
|---|---|
| No measuring: no dimensions, area, angle or scale | Dimension, area/perimeter, 3-point angle, calibration, units, Excel export |
| No rulers, guides or protractor | Editor rulers with guides, plus a floating on-screen ruler and protractor |
| No polygon highlight | Polygon with any number of edges, editable vertices |
| Crop is final | Adjustable crop that can be removed later |
| Reported scaling bugs with mixed-DPI / multiple monitors | Per-monitor-DPI aware: captures in true physical pixels |
| Annotations flattened once exported | `.snapm` project keeps everything editable |
| Scrolling capture unreliable | Scrolls the window, lines the pieces up even when the app scrolls by fractions of a pixel, and keeps sticky headers and status bars once (even when they show a changing number) |
| No OCR built in | Copy text from pictures or the screen with Windows' own text recognition |

Not included (yet): upload plugins.

## Build from source
Run `build.cmd`. It uses `csc.exe` from `C:\Windows\Microsoft.NET\Framework64\v4.0.30319` and the Windows metadata in
`C:\Windows\System32\WinMetadata`, so nothing needs installing.
`build.cmd test` builds `SnapMeasure.test.exe`, a copy that also holds the self-test (the released `SnapMeasure.exe` never does); `SnapMeasure.test.exe --selftest <folder>` then runs the 399 built-in checks.
The normal `build.cmd` leaves the test code out of the exe.
The icon is drawn in code (`AppIcon.Render` in `src/App.cs`). After changing it, delete `app.ico` and run `build.cmd`:
it writes a new multi-size `app.ico` (16–256 px) and builds it into the exe. `docs/icon.png` is the 256 px picture used above.

## Licence
MIT – see [LICENSE](LICENSE). You can use, change and share SnapMeasure freely; keep the copyright notice.
