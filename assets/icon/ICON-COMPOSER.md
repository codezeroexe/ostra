# Making the Mac app icon in Icon Composer

About five minutes. Icon Composer comes with Xcode: Xcode menu, Open Developer Tool, Icon Composer.

The layers are in this folder. To regenerate them: `python3 assets/icon/make_layers.py`.

| File | Used for |
| --- | --- |
| `foreground-ring.svg` | the mark, white |
| `foreground-ring-dark.svg` | the mark in brand blue, for Dark |
| `background-light.svg` | brand blue `#2A47E0` |
| `background-dark.svg` | near-black `#0B0B0D` |

## Steps

1. New icon (File, New).
2. Drag `foreground-ring.svg` onto the canvas. It becomes a layer, already centred. Leave its scale at 100%.
3. Click the icon's background (the top item in the sidebar). In the inspector set **Fill** to a solid colour `#2A47E0` for **Default**.
4. In the appearance switcher under the canvas choose **Dark**, and set the background fill to `#0B0B0D`.
5. Still in Dark, select the ring layer and give it the dark variant: either set its fill to `#4F6BFF`, or drag `foreground-ring-dark.svg` in as its image for Dark only.
6. Check **Mono** and **Tinted** in the same switcher. The ring and the base line should stay clearly visible. Adjust nothing else.
7. Save as `assets/icon/Ostra.icon` (File, Save).
8. Give Windows the same logo, then commit `desktop/src/Ostra.Desktop/Assets/ostra.ico`:

   ```bash
   python3 assets/icon/make_layers.py
   ```

9. Rebuild:

   ```bash
   cd desktop && ./build-mac.sh
   ```

The script prints `Icon: compiled from Ostra.icon.` and the app in `desktop/publish` carries the new icon.
Without `Ostra.icon` it falls back to `assets/logo/ostra-1024.png`.

Finder caches icons. If the old one still shows, move the app to another folder and back.
