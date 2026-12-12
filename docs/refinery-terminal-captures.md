# Refinery terminal: screenshots needed

Refinery work orders can now be tracked on their own, in two ways:

- **From the game log (works now).** When the game logs "A Refinery Work Order has been Completed at <station>", the
  order at that station due nearest that moment is marked DONE (typed orders too). Nothing to turn on.
- **From the refinery terminal.** While you are not mining, the app looks for the terminal's work-order panels (Levski's
  grey header bars, or the hatched blocks of the rest stops) and reads each one with the line model from fixed places
  measured in its header (`src/Mining.Reader/Refinery/RefineryTerminalReader.cs`). A panel counts only when its title
  reads SETUP, PROCESSING or COMPLETED. On a labelled sheet of 54 tester and own captures (Levski, Pyro Gateway, CRU-L1 at
  1080p to 4K, and 30 frames with no terminal) it reads 96% of the labelled fields and finds no panel where there is none.

The order book behind it (agreement between readings, quotes, matching, completion, collection, the orders file) is
tested and does not depend on the screen reader.

## What to capture

Take each at your normal resolution and FOV, standing at the terminal, nothing in front of it. Two or three of each is
better than one. Where a step says "while", press the key while that screen is up.

1. **SETUP with a quote**: put ore in, pick a method, press the button that shows the cost and time. Capture while
   TOTAL COST and PROCESSING TIME are on screen, before you confirm.
2. **The moment after CONFIRM**: the "order accepted" box over the panels.
3. **PROCESSING**: one order running, its panel showing WORK ORDER n, the rows and TIME REMAINING. If you have two or
   more running, one with all of them side by side.
4. **A long order** (over an hour), so the hours-and-minutes time is seen.
5. **COMPLETED**: an order done, before you collect it.
6. **WORK ORDER DELIVERED**: the notice right after collecting.
7. **The capacity panel**: the REFINERY CAPACITY panel left of the orders.
8. **Places**: the above at **Levski**, and if you can, at a **Stanton** L-point station and at a **Pyro** station or
   gateway (Pyro's terminals are said to look different: a striped coloured block instead of the grey bar).
9. **One with ore in many rows**, so the list scrolls.

## How

Use the app's training capture hotkey: **Alt+Shift+T** by default (Settings → Hotkeys → Training capture). It saves
the last frame the app read as a PNG, with a small `.json` beside it, in the training folder (Settings → Training
captures → Folder; `%LOCALAPPDATA%\MiningOverlay\training` by default). The game must be the window in front.

Captures stay out of the repository. Tell the session which files are which (for example "raw\argo-fov85-0042.png is
the SETUP quote at Levski").

## What happens with them

The captures set the reader's numbers: the bar colour and size, the band colours for SETUP / PROCESSING / COMPLETED,
how tall a panel is, where the station name and the delivered notice stand, and then fixed field places measured in
the bar's width. The reader is then run over all of them, and only once it reads them right is the checkbox worth
turning on by default.

While it is on, what the tracker made of each reading goes to `refinery-notes.txt` in the app's folder: useful to send
back when an order is missed or wrong.
