# Bazooka Lens

Bazooka Lens is a Dalamud plugin for native high-resolution FFXIV screenshots.

It temporarily scales the game render target (up to `4.00x` within safe `8192px` per-axis limits) or solves the scale from a target long edge, hides the game UI, captures full-frame or cropped screenshots, and restores the original resolution and UI right away while saving images in the background. When ReShade addon events are available, scaled captures use the post-effects texture so the saved image includes the active preset (and can optionally save a single-frame pre-effects `_raw` copy).

## Custom repository URL

```text
https://raw.githubusercontent.com/bloooowfish/MyPluginMaster/refs/heads/main/repo.json
```

## Quick Use

Open the plugin window with `/blens` (or from the Dalamud plugin list), and press **Shoot** in the pinned top bar. The UI automatically follows your Dalamud language (**English** / **Korean** / **Auto**) and stays visible inside GPose.

Default settings:

- Size mode: `Scale` (`2.00x`)
- Capture mode: full frame
- Guide overlay: Rule of Thirds (`3 x 3` grid default)
- Wait policy: `Auto`
- Self-timer: `Off`
- Save path: Bazooka Lens plugin screenshot folder
- Image format: `PNG` (24-bit RGB)

### Main Window

- **Top Shoot Bar**: **Shoot** (or **Cancel** during timer/capture), live output resolution preview, configured shortcut, 6-state ReShade badge (`ADOF`, `No DOF`, `FX Off`, `Fallback`, `RS Idle`, `Viewport`) with hover details, **Settings** gear, and **Mini Bar** toggle.
- **Shot Profiles**: save and recall combinations of size, region (stored as normalized `0..1` ratios so framing survives window resizes), guide, wait policy, and format. Use `/blens shoot @<profile>` or `/blens profile <name>` from macros.
- **Size Mode (`S` / `T`)**: toggle between **Scale** (`1x`, `1.5x`, `2x`, `2.5x`, `3x`, or custom up to `4.00x` with automatic `8192px` per-axis safe capping and disabled out-of-range presets) and **Target Long Edge** (`3840`, `5120`, `7680px`, or custom `256–8192px`, solved from the cropped region when **Region** is enabled).
- **Frame & Region**: switch between **Full** and **Region**, launch the region **Edit** overlay, toggle click-through **Preview**, pick aspect presets (with **Flip** and persistent **Lock**), **Center**, **Reset 75%**, or toggle exact `X/Y/W/H` pixel inputs.
- **Guides, Wait & Timer**: pick from 7 dual-stroke framing guides (or `None`), ReShade wait policy (`Fast` / `Auto` / `Long`), and self-timer (`Off` / `3s` / `5s` / `10s`).
- **Last Capture Footer**: thumbnail preview (click to open the 100% **Focus Loupe**), **Copy** (file to clipboard), **Share JPG** (`2048px` or `4096px`), **Folder**, and **Recent Captures** (session ring buffer of the last 8 shots).

### GPose Mini Viewfinder Bar

Switch to the compact single-row mini bar from the main window header or enable auto-open/auto-close on GPose entry/exit under **Settings → Feedback & Mini Bar**.

- Dock near the **Top** or **Bottom** edge, or leave **Floating**.
- Collapses lower-priority controls automatically when narrow while keeping **Shoot** and output dimensions visible.
- Shows countdown time and **Cancel** during a self-timer, hides cleanly during capture so it never appears in screenshots, and displays the latest thumbnail with **Copy** and **Share JPG** right after capture.

### In-Game Recent Captures & Focus Loupe

- **Recent Captures** shows the last 8 screenshots from the current session with 320px thumbnails, `[RAW]` markers, missing-file dimming, and inline delete confirmation.
- **Focus Loupe** lets you check focus inside the game at **Fit**, **100%**, or **200%** (double-click to toggle, drag to pan), switch between **After** and **Before (RAW)** when `_raw` saving is enabled, and run **Copy**, **Share JPG**, or **Folder** directly.

### Settings Window

- **Output**: **Language** (`Auto` / `English` / `Korean`), **Shortcut** (up to 2 modifiers `Ctrl`/`Shift`/`Alt` + 1 key, or standalone `F1–F24`), **Save Folder**, **Filename Template** (`{date}`, `{time}`, `{zone}`, `{preset}`, `{w}`, `{h}`, `{scale}`, `{aspect}`, `{mode}`, `{seq}` with live preview and optional `yyyy-MM-dd` date subfolder), **Image Format** (`PNG` 24-bit RGB, `JPEG` 4:4:4 quality `80–100` default `92`, `BMP` lossless), **Share JPG Long Edge** (`2048px` or `4096px`), **Auto-copy file after capture**, and opt-in **Technical Metadata** (excludes character name, world name, and OS username).
- **Capture & Guides**: **Keep game UI** (default off; notes other Dalamud windows will also be captured), **Save pre-ReShade original (`_raw`)**, guide opacity/color, edit & preview veil opacity, and **Magnetic snap**.
- **Feedback & Mini Bar**: progress HUD, shutter flash, native FF14 shutter sound (SE 33 with **Test** preview), completion toast (4 positions + thumbnail), and GPose mini bar auto-open/close/docking.
- **Diagnostics**: **Additional wait frames** (`0–3600`, default `0`), live runtime status table, **Refresh ReShade**, **Restore display**, **Restore UI**, and redacted **Copy report**.

## Region Editor & Framing Guides

Opening region editing keeps a stationary top edit bar so flipping portrait/landscape never moves controls away from your cursor.

- **Rotate GPose camera while framing**: input passes through to the game outside the border, resize handles, center move grip, and edit bar, so right-dragging rotates the camera without closing the editor.
- **Finish / Cancel**: use **Done** to keep edits or **Cancel** to restore the previous region.
- **Precision controls**: drag the center `+` grip to move, drag corners or edges to resize, hold `Shift` to temporarily invert **Aspect Lock**, hold `Alt` to bypass `8px` magnetic snapping, nudge with Arrow keys (`1px`, or `Shift+Arrow` for `10px`), and undo drag steps with `Ctrl+Z`.
- **7 Dual-Stroke Guides**: dark outer + bright inner strokes stay readable on snow and bright skies — **Rule of Thirds**, **Center Cross**, **Grid** (`1–24` rows/cols), **Golden Ratio**, **Diagonals**, **Golden Spiral** (4 orientations), and **Circle Safe Area** (plus **None**).

## Commands

All commands use `/blens`:

```text
/blens                           Open the main window.
/blens help                      Show the command summary.
/blens shoot [scale]             Capture using current settings (optional 1-shot scale override).
/blens shoot @<profile> [scale]  Capture using a saved shot profile.
/blens profile <name>            Apply a saved shot profile.
/blens open-folder               Open the screenshot folder.
/blens restore-ui                Restore game UI visibility.
/blens restore-display [force]   Restore the configured display mode.
```

Diagnostic/debug commands are also available (`status`, `reshade-status`, `reshade-events start|stop|status`, `capture*`, `resize-probe`). For normal use, prefer the GUI or `/blens shoot`.

## ReShade & Restore Behavior

- **Capture Pipeline**: hide game UI (unless **Keep game UI** is on) and plugin windows, resize render target, wait for ReShade reload and active **Wait Policy** (`Fast` / `Auto` / `Long`), capture final frame (plus optional single-frame `_raw` copy before effects), immediately restore original resolution and UI, and save files asynchronously on a background queue.
- **Focus Recovery**: on supported ReShade `6.0–6.8` runtimes, active qUINT ADOF and CinematicDOF states are inspected on the exact candidate frame so shots wait for focus stability. If effects are confirmed globally disabled (including toggled off via hotkey), capture uses direct viewport readback and skips recovery waiting immediately.
- **Safe Cancel**: pressing the capture shortcut again (or clicking **Cancel**) stops waiting before the shutter, restores the original resolution and UI cleanly, and leaves the game usable.
- **High-Res Progress HUD**: renders the 5-step progress indicator (`Resize › ReShade › Focus › Shot › Restore`) with a high-resolution subset font so text remains sharp during upscaled capture, and hides itself cleanly right before the screenshot texture is read back.
- **Viewport Fallback Safety**: if ReShade is detected but its capture bridge cannot start, or recovery times out, capture stops rather than silently dropping effects.
