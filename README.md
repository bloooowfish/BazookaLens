# Bazooka Lens

Bazooka Lens is a Dalamud plugin for native high-resolution FFXIV screenshots.

It can temporarily resize the game render target, hide the game UI, capture the full frame or a configured region, and restore the original resolution afterward. When ReShade addon events are available, scaled captures use the post-effects texture so the saved image includes the active preset.

## Custom repository URL

```text
https://raw.githubusercontent.com/bloooowfish/MyPluginMaster/refs/heads/main/repo.json
```

## Quick Use

Open the plugin window from Dalamud, then use **Shoot** in the pinned top bar.

Default settings:

- Scale: `2.00`
- Capture mode: full frame
- Guide overlay: rule of thirds
- Grid defaults: `3 x 3`
- Save path: Bazooka Lens plugin screenshot folder
- Image format: `PNG`

Pinned top **Shoot** bar (always visible above tabs):

- **Shoot**: starts a settings-backed capture (and shows the configured shortcut on the button).
- **Status & ReShade pill**: displays capture readiness (`Capturing...`, `Shortcut recording...`, `Finish editing scale`, `Editing text`, or `Ready`) alongside a color-coded ReShade status badge with detailed hover tooltip.
- **Live Output Resolution**: shows the calculated output dimensions, format, mode (`Full` or `Region`), aspect ratio, estimated BMP size, and warnings for large BMPs or `>8K` resolutions.
- **Capture Feedback**: displays success, recovery warnings, or capture errors directly in the window, with quick **Open File**, **Open Folder**, and **Copy Path** buttons after a capture.

**Capture** tab:

- **Scale**: choose `1x`, `1.5x`, `2x`, `2.5x`, or `3x` (active preset is highlighted), or type a custom scale (`> 0` up to `4.00`, at most two decimal places) and press Enter or unfocus to apply.
- **Region & Guides**: toggle **Use Region**, open the interactive **Edit Overlay** (automatically enables a centered region if needed), or toggle the click-through **Preview** overlay while posing in GPose. Includes toggleable aspect ratio presets (`Free`, `1:1`, `5:4`/`4:5`, `4:3`/`3:4`, `3:2`/`2:3`, `16:10`/`10:16`, `16:9`/`9:16`, `2:1`/`1:2`, `21:9`/`9:21` — clicking an active ratio flips width and height), **Center**, **Reset 75%**, `X`/`Y`/`W`/`H` pixel inputs (committed on Enter or focus loss), and **Overlay Guides** (`None`, `Rule of Thirds`, `Center Cross`, `Grid` with **Rows**/**Columns**, or `Golden`).

**Settings** tab:

- **Output**: configure the save path (Enter or focus loss to apply, folder picker button, **Use Default**, **Open Folder**, or **Revert** on error) and **Image Format** (`PNG` or `BMP`).
- **Shortcut**: shows `Current: (not set)` until a shortcut is configured. Use **Set Shortcut** or **Clear Shortcut**.
- **Feedback**: toggle **Show capture progress HUD**, **Shutter flash**, **Shutter sound (FF14 SE)** (with a **Test** button to preview native SE 33), and **Show completion toast** (all enabled by default).
- **Advanced**: expand for **Additional wait frames** (`0`–`3600`, default `0`).

## Commands
Everything you can do in the GUI can also be done with commands.
But I doubt anyone would go out of their way to use commands, right?

All commands use `/blens`.

```text
/blens help
```

Prints the command summary.

```text
/blens shoot [scale]
```

Captures using the plugin window settings. If `scale` is provided, it overrides the configured scale for that one shot.

```text
/blens open-folder
```

Opens the screenshot folder.

```text
/blens status
/blens reshade-status
/blens reshade-events start|stop|status
```

Writes runtime and ReShade diagnostic status to `/xllog`.

Manual capture/debug commands are also available:

```text
/blens capture [before|after] [hide-ui]
/blens capture-scale scale [before|after] [hide-ui]
/blens capture-region x y w h [before|after] [hide-ui]
/blens capture-region-scale x y w h scale [before|after] [hide-ui]
/blens resize-probe scale [dry-run|device]
/blens restore-ui
/blens restore-display [force]
```

For normal use, prefer `/blens shoot [scale]` or the GUI **Shoot** button.

## Region Capture

The region coordinate origin is the top-left corner of the current game viewport.

In the **Capture** tab:

- **Use Region** enables or disables cropped region capture while preserving your region coordinates.
- **Edit Overlay** enables a centered 75% region if **Use Region** is off and opens the interactive overlay editor.
- **Preview** toggles a click-through framing preview overlay showing guides and region framing while keeping GPose controls interactive (automatically hidden during capture and restored afterward).
- Quick aspect presets (`Free`, `1:1`, `5:4`/`4:5`, `4:3`/`3:4`, `3:2`/`2:3`, `16:10`/`10:16`, `16:9`/`9:16`, `2:1`/`1:2`, `21:9`/`9:21` — click an active preset to flip width and height), **Center**, **Reset 75%**, and `X`/`Y`/`W`/`H` fields adjust the region numerically.

In the overlay:

- Drag inside the rectangle to move the region.
- Drag any of the 4 corner brackets or 4 edge handles to resize; hold `Shift` during a corner drag to lock the current aspect ratio.
- Use the floating top toolbar for **Done**, **Center**, **Reset 75%**, and quick aspect ratios (`1:1`, `5:4`/`4:5`, `4:3`/`3:4`, `3:2`/`2:3`, `16:10`/`10:16`, `16:9`/`9:16`, `2:1`/`1:2`, `21:9`/`9:21` — click an active ratio to flip width and height).
- Right-click to close the overlay.
- Overlay guides (`None`, `Rule of Thirds`, `Center Cross`, `Grid`, `Golden`) are shown in both the overlay editor and framing preview and are never captured.

## Shortcut Capture

Use **Set Shortcut** in the plugin window to record a keyboard shortcut.

Shortcut rules:

- Keyboard only for now.
- At most three keys.
- The first two keys, if present, must be modifiers: `Ctrl`, `Shift`, or `Alt`.
- Normal keys require at least one modifier.
- Function keys can be used without a modifier.

## ReShade Behavior

When ReShade addon exports are detected, Bazooka Lens auto-starts its event bridge and waits for post-effects output at the requested resolution before capturing.

Focus recovery is automatic. On supported ReShade `6.0–6.8` runtimes, active qUINT ADOF and CinematicDOF settings determine the recovery period, and their internal focus values must remain stable before a shot is accepted. Reloading effects or changing the preset restarts this check. At 1x, a steady measured focus can shorten the wait. When R16F focus textures settle after the initial guard window (`30`+ frames and `500 ms`) with `10`+ samples within the R16F quantization band over at least `250 ms`, early DOF confirmation finishes the wait without waiting out the full theoretical curve. After resizing or reloading, the full warmup applies. Each known DOF is checked on the frame that will actually be saved. Slow autofocus can take longer at high resolutions. The three-minute timeout measures lack of progress through the required frames.

When the capture progress HUD is enabled, Bazooka Lens activates a clean-frame HUD hide gate (`3` clean frames on ReShade post-effects captures, or presentation delay ticks on viewport captures) right before copying the final screenshot texture so the HUD never appears in saved images. After restoring the original resolution, ReShade recovery confirmation uses an adaptive recovery timeout (`30s–90s`) scaled from the upscale reload duration.

**Advanced → Additional wait frames** adds an optional delay after automatic recovery. It defaults to `0` and normally needs no adjustment. Other runtime versions use a conservative frame delay without inspecting shader internals; other shaders do not have shader-specific focus checks.

The capture request ignores pre-resize textures whose dimensions do not match the expected scaled target. This avoids saving stale 2560x1440 frames during a 3840x2160 or 5120x2880 capture.

Without ReShade, or when ReShade effects are confirmed globally disabled on a supported runtime, Bazooka Lens uses viewport capture. If ReShade is detected but its bridge cannot start, or recovery times out, the shot is stopped instead of silently switching capture paths.

## Restore Behavior

Scaled captures first retain an independent screenshot texture, restore the original resolution and game UI, and then encode and save the image. The completion message reports recovery separately from saving; a recovery warning does not discard an otherwise valid screenshot.

Plugin unload or cancellation still attempts bounded resolution and UI recovery. ReShade recovery is confirmed from fresh output at the original dimensions, rather than preset event history.
