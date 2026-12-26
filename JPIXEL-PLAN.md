# Jpixel release plan

Ship one complete native Windows release. Keep the desktop island responsive while idle and verify its impact during gameplay.

## Release scope

- **Desktop island** with a compact collapsed view, a configurable monitor and an assignable keyboard shortcut.
- **Media controls** through Windows media sessions, including Spotify.
- **Per-app volume** for active audio sessions, with separate volume and mute controls.
- **Microphone mute** with an assignable global shortcut and visible status in both the desktop island and gaming HUD. Target the Windows default communications input, with an explicit device override. Follow device changes and display an unavailable state when the selected input disappears. Apps using another input are unaffected.
- **File shelf** that keeps references to original files and supports dragging them back into other apps. Surface missing files when their paths change.
- **Quick launcher** for explicitly pinned apps and folders.
- **Gaming HUD and per-game profiles** with a click-through strip for borderless fullscreen. Show game FPS and total CPU use by default, with optional GPU, RAM and frame-time statistics. Each profile can show the HUD or hide the island entirely. Return to the desktop view after switching away from the game.

## Implementation

Use C++ and Win32 for an original, compact desktop overlay. Subscribe to Windows media and audio notifications and redraw desktop controls when their visible state changes. Read FPS from Windows frame-presentation events and count frames for the foreground game. Collect telemetry only while the HUD is visible and refresh the displayed values about once per second. Release the telemetry session when the HUD closes.

## Release checks

- Verify media controls, per-app audio, mic status and the mute shortcut, including input changes and disconnection.
- Verify file drag and drop in both directions, pinned launcher entries, monitor changes and switching between a game and the desktop.
- Target under 20 MB of private working set and under 0.1% average CPU while collapsed and idle. Check for sustained GPU activity while static and for memory growth after repeated expansion and file-shelf use.
- In the VALORANT practice range with borderless fullscreen enabled, compare HUD on and off under the same settings. Measure Jpixel CPU and GPU use and compare game frame times. Confirm the HUD stays visible, accepts no mouse input and stops collecting when hidden. Treat compatibility as unverified until this check passes.
