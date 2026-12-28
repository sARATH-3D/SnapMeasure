# SnapMeasure privacy policy

*Last updated: 23 December 2026*

SnapMeasure is a screenshot and measuring tool made by sARATH. It runs entirely on your PC.

**What it collects:** nothing. SnapMeasure has no telemetry, no analytics, no advertising and no account.

**Your pictures and measurements** stay on your PC. They are saved only where you choose (or in your save folder),
and copied only to your clipboard when you ask.

**Recent files and closed drawings:** SnapMeasure keeps a list of recently opened and saved files, and editable copies
of the last 5 closed drawings that were not saved as a `.snapm` project in `%LOCALAPPDATA%\SnapMeasure\Closed drawings` (never in the
program folder, so sharing a portable copy does not share them). Unsaved drawings that Windows closed (a restart or an update) are kept
there for 30 days, even with this switched off. A copy
holds the original picture, also under pixelated areas. They never leave your PC. Switch this off, or clear it, in
*Settings → Output*.

**Text recognition (OCR) and PDF pages** use the components built into Windows. Nothing is sent anywhere.

**Other files SnapMeasure writes on your PC.** None of them leaves it:

* `%TEMP%\SnapMeasure-pdf-*.pdf`: a copy of a PDF whose folder path is longer than 239 characters, because Windows cannot open such
  a path directly. It is deleted when SnapMeasure closes; one left behind by a crash is deleted the next time such a PDF is opened,
  once it is more than a day old.
* `%TEMP%\SnapMeasure-error.log`: the details of an unexpected error (technical text that can include file names and folder paths).
  It is kept under 256 KB and you can delete it any time.
* `%LOCALAPPDATA%\SnapMeasure\stats.txt`: how many captures you have made (a number, used for the "100 captures" thank-you note).
* `%LOCALAPPDATA%\SnapMeasure\Explorer` (portable version only): a copy of the program that Windows loads to show thumbnails of
  `.snapm` files in File Explorer. If you approve the preview pane in *Settings → Output*, a copy goes to
  `C:\Program Files\SnapMeasure\Explorer` as well. Both hold no pictures or measurements.
* `%TEMP%\SnapMeasure`: a small start-up speed profile made by Windows, and the picture copies that *Open in Paint* makes
  (`Paint-*.png`). Copies more than 2 days old are deleted the next time SnapMeasure starts or opens Paint. SnapMeasure
  does not delete a copy you saved in Paint, but Windows may when it cleans its temp folder. You can delete them any time.

**Settings** (capture keys, save folder, file name pattern …) are kept in `SnapMeasure.ini` on your PC.

**Internet:** the portable version goes online only when you click *Check for updates* in the About window, to read the
latest version number from GitHub. The Microsoft Store version never does this; the Store updates it.

**Questions:** open an issue at https://github.com/sARATH-3D/SnapMeasure/issues
