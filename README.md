# DesktopBoxes

Frosted glass boxes that keep your Windows desktop tidy.

![Demo](docs/demo.gif)

## Features

- **Auto sort** - desktop files show up in boxes by type. The files themselves stay where they are.
- **Live glass** - a smooth blur that follows animated wallpapers.
- **Drag to arrange** - icons glide aside, within a box or between boxes.
- **Add anything** - drop a program, file, folder or drive from anywhere. The original stays put, the box gets a shortcut.
- **Snap** - drop a box on another one and it lines up beside it.
- **Icon or list view** - with search, sorting and smooth scrolling.
- **Clean look** - hide the buttons and file sizes, roll boxes up, pick a theme.
- **Private** - no network code, no account, no installer.

![Boxes](docs/boxes.png)

![Menu](docs/menu.png)

## Download

Get `DesktopBoxes.exe` from the Releases page and open it. Made for 64-bit Windows 11.

The exe is not signed, so Windows may show a warning the first time.
Settings are kept in `%APPDATA%\DesktopBoxes`, or next to the exe if a `settings.xml` is there.

`Ctrl+Alt+Z` shows or hides all boxes. Everything else is in the `...` menu and the tray icon.

## Build

No tools to install, it uses the C# compiler that comes with Windows:

```
powershell -ExecutionPolicy Bypass -File build.ps1
```

## Credits

Inspired by [ZenDesktop](https://github.com/jaimitus/ZenDesktop). The glass look follows the FrostyGlass theme for Windhawk.
