# M's terminal for macOS

The macOS screen saver types its own Objective-C source in a scrolling terminal. At the end of each cycle, it pairs a message with one of the four original logos. Each shuffled round uses all four logos, with no repeat between rounds.

## Build and install

On macOS with Xcode or the Xcode Command Line Tools installed, run the following from the repository root.

```sh
sh macos/build.sh
```

The build produces `bin/macos/M's terminal.saver`, an ad hoc-signed universal bundle for Apple silicon and Intel Macs running macOS 11 or later.

Double-click the bundle in Finder and confirm installation for your user account. You can also copy the bundle into `~/Library/Screen Savers/`. On macOS 26 and later, open **System Settings → Wallpaper → Screen Saver → Custom**, scroll down to **Other**, and select **M's terminal**. Older releases have a dedicated **Screen Saver** or **Desktop & Screen Saver** settings pane.

Click **Options** next to the selected screen saver to set the end message, message font size, typing time, and message display time. Enable **Matrix-style rain** to show falling green characters before each end message. The typing time controls how long the rain runs. A typing time of 0 uses randomized typing speed. macOS hosts the preview and manages the screen saver across displays.
