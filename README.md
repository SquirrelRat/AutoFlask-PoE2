# AutoFlask-PoE2
An **ExileCore2**. plugin that simplifies flask usage automatically and auto-disconnect

<img width="941" height="710" alt="image" src="https://github.com/user-attachments/assets/f78d23e5-a530-4c01-91cc-c66147c91435" />

---

## Features

*   **Auto-Flask**: Automatically use Life and Mana flasks based on health/mana percentage.
*   **Panic Mode**: Secondary lower thresholds that bypass cooldowns for emergencies.
*   **Auto-Disconnect**: Instantly sever the TCP connection if health gets critically low.
*   **Smart Safety**: Built-in checks for Town, Hideout, Grace Period, and Invulnerability.
*   **Visual Overlays**: Shows flask charges and a "flash" effect when triggered.

<img width="107" height="125" alt="image" src="https://github.com/user-attachments/assets/53e0c167-8458-46f8-97f3-29aff5176449" />

---

## Installation

1.  Place the `AutoFlask` folder into `ExileCore2/Plugins/Source/`.
2.  Restart **ExileCore2**.
3.  Enable **AutoFlask** in the settings menu (**F12**).

---

## Configuration

*   **Master Enable**: Toggle the entire plugin logic.
*   **Flask Keys**: **IMPORTANT** - You must set your flask hotkeys in the settings (default is 'None').
*   **Thresholds**: Set the % at which you want flasks to trigger.
*   **Debug Info**: Enable this to see real-time vital percentages and any "Blockers" preventing the plugin from acting.

<img width="489" height="95" alt="image" src="https://github.com/user-attachments/assets/7acd4759-6848-444c-bce6-d8785df0f0a1" />
