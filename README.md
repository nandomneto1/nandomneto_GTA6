# nandomneto_GTA6

A Windows keyboard-and-mouse preset for VIctory-NVIDIA v2026.11.28.01. The launcher starts the renderer as `runtime/nandomneto.exe` with the Series X graphics profile, the dock water settings and the road-car bindings tested on the RTX 5090 Laptop GPU.

## Requirements

- 64-bit Windows with Windows PowerShell 5.1, Python 3.11 or later, and the ViGEmBus driver for the virtual controller.
- A compatible local game installation containing `game_scarlett_master.exe`, `data.rpf` and `data/ttdb/ui/platform.ttpf`. The package contains binary patches for two assets. You supply the original game files.
- Space for the prepared game directory. On the same drive, setup attempts to hard-link unchanged files. Across drives or where hard links are unavailable, it copies them, which can require space for another installation.

## First launch

1. Download and extract the repository, or clone it. Put the package in its own folder, separate from the original game folder.
2. Open a terminal in the folder containing `nandomneto.cmd`. Run the following command and enter the **original game folder** when prompted.

   ```powershell
   py -3 prepare.py
   ```

3. Wait for the completion message. Setup validates the input and output hashes for both patches and places the prepared files under `game/`.
4. Double-click `nandomneto.cmd` and focus the game window. On later launches, use the same shortcut. Setup only needs to run once per package folder.

## Default controls

| Action | Input |
| --- | --- |
| Walk or steer | W, A, S, D |
| Accelerate in a road car | W |
| Brake, then reverse after stopping | Hold S |
| Turn the camera | Move the mouse |
| Aim / fire | Right / left mouse button |
| Interact or enter a vehicle | F |
| Sprint / jump / crouch | Shift / Space / Ctrl |
| Weapon wheel / map | Tab / M |
| Edit controls | F9 while the game has focus |

F9 opens [bindings.ini](pc-controls/bindings.ini) in Notepad. Save your changes and return to the game. Keep each action once and avoid assigning one key to multiple actions. You can also use [Edit bindings in Notepad](pc-controls/Edit%20bindings%20in%20Notepad.cmd).

The helper translates relative mouse movement into virtual right-stick input. Sensitivity defaults to **4.5**. To adjust it while playing, save a value from **0.5 to 5.0** in [mouse-sensitivity.txt](pc-controls/mouse-sensitivity.txt), using a decimal point. More gain makes smaller movements turn faster. The game still limits the maximum turn rate.

## Graphics and local files

The [profile](profile.json) requests a 1706×960 scene, DLSS Quality, 2560×1440 output, borderless fullscreen and 6× frame generation. Generated frames do not measure the original render rate. A sustained 30 rendered FPS at native 1080p has not been verified.

The launcher keeps saves in `data/`, cache in `cache/` and diagnostic logs under `localappdata/victory/logs/`. These directories are private to the local package and are excluded from Git. Back up `data/` before replacing a used installation.

## Troubleshooting

| Symptom | What to check |
| --- | --- |
| Setup reports an incompatible file | Select the original, unmodified game folder. Setup checks the exact asset versions before accepting the prepared directory. |
| Setup says the game directory already exists | For a prepared installation, launch `nandomneto.cmd`. For a clean setup, extract the package to another folder. |
| Windows blocks the renderer | This release is unsigned. Renaming it does not change Windows application-control decisions. On a managed PC, provide the block event to the administrator. |
| Keyboard works but the camera is still | Use the standard launcher, focus the window, and verify that ViGEmBus is installed. Press F8 to resume the helper after using the renderer menu. Inspect the latest mouse log for the helper readiness message. |
| The launcher closes with an error | Run `nandomneto.cmd` from a terminal to see the message. Once setup is complete, the command below checks the launcher configuration and file hashes without starting gameplay. |

```powershell
.\nandomneto.cmd -CheckOnly
```

The packaged renderer has SHA-256 `49CEBC4FAC51CEDE9C8CCA151C37F34C82D4733AA95093AB3BEA9AF9D60FBB33`. The repository includes the [license](LICENSE) and the bundled third-party notices alongside their components.
