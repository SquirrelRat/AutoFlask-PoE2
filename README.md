# AutoFlask

AutoFlask is an [ExileCore2](https://github.com/exilecore2/ExileCore2) plugin for Path of Exile 2. It presses your life and mana flask keys for you based on your health and mana, and it can sever the connection if health falls too low.

![AutoFlask settings](https://github.com/user-attachments/assets/f78d23e5-a530-4c01-91cc-c66147c91435)

## What it does

- **Life flask** — presses your life flask key when health drops to the threshold you set.
- **Mana flask** — presses your mana flask key when mana drops to the threshold you set.
- **Panic mode** — a second, lower threshold for each flask. Below it the flask fires straight away, ignoring the cooldown and any active flask effect, with presses still spaced at least 400 ms apart. Use it for emergencies.
- **Auto-disconnect** — severs the TCP connection when health reaches a threshold. Useful as a panic button to avoid losing gear.
- **Smart safety** — won't act in town or your hideout, during the grace period after entering an area, or while you are invulnerable. It also ignores you while the chat is open.
- **Flask overlays** — draws remaining charges above each flask and flashes the flask icon when the plugin uses it.

The plugin works out which flask slot holds the life flask and which holds the mana flask by reading the flask type, so you can keep them in either slot. The slots get checked a few times a second.

## Installation

1. Drop the `AutoFlask-PoE2` folder into `Plugins/Source/` under your ExileCore2 folder.
2. Start the HUD. It compiles the plugin on launch.
3. Open settings with F12, turn AutoFlask on, and set the flask keys. Until you do, the plugin does nothing.

## Settings

The settings window has four tabs.

**Flasks**
- **Enable AutoFlask** — turns the whole plugin on or off.
- **Life flask** — enable toggle, health threshold, panic threshold, cooldown in milliseconds, and charges to keep. The last one stops the plugin from using the flask if it would leave fewer charges than that.
- **Life flask key** — the key your life flask is bound to in game.
- **Mana flask** — same controls for mana.
- **Mana flask key** — the key your mana flask is bound to in game.

**Disconnect**
- **Disconnect at low health** — toggles auto-disconnect. It does not fire during the grace period after entering an area, so a fresh zone will not kick you out.
- **Health threshold %** — disconnect at or below this health percentage.
- A warning appears if the disconnect threshold is at or above the life panic threshold, because then the panic flask never gets to fire first.
- **Sever connection now** — test button. It asks you to confirm first, since it kicks you straight to the login screen.

**Behaviour**
- **Pause in town** / **Pause in hideout** — stops automatic flasks and overlays in those places.
- **Skip invulnerable check** — use flasks even when the game reports you as invulnerable. Turn this on if flasks stop firing for no clear reason.
- **Reserved counts as spent** — percentages use unreserved health and mana, so auras that reserve do not skew the numbers.
- **Random extra delay ms** — adds up to this much random wait to the cooldown after each use, to look less like a bot.
- **Show debug overlay** — draws health, mana, recent flask presses, and the current blocker on screen.

**Visuals**
- **Flash flask on use** — fades a box over the flask icon when the plugin uses it.
- **Flash fade ms** — how long the flash takes to fade out.
- **Flash colour** — colour of the flash.
- **Show charge numbers** — draws current and max charges above each flask. The numbers refresh a few times a second.

## Notes

- The flask keys start as None. The plugin will not press anything until you set them.
- The logout test button is intentionally hard to hit by accident: it asks for confirmation first.
- If you run into trouble, turn on Show Debug Overlay. It prints the current blocker, health and mana, slot status, and recent presses. That is usually enough to see why a flask is not firing.

## Credits

AutoFlask is built on ExileCore2 and the squirrelrat settings style, shared with the other house plugins.
