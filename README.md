# OpenMod

A free, lightweight, open-source Windows desktop game trainer launcher built as a community-driven alternative to WeMod/Wand—with **zero paywalls, no mandatory accounts, and offline-first support**.

## Features

* **Community Trainer Sync:** One-click sync downloads community-maintained `.json` trainer profiles directly from [`openmod-launcher/trainers`](https://github.com).
* **Restart-Proof Memory Engine:** Supports **AoB (Array of Bytes) signature patching** (with `??` wildcards and automatic byte restoration), **multi-level pointer chains**, **value freezing**, and **instant one-shot stat additions**.
* **Steam Library Auto-Detection:** Automatically scans your Windows Registry and Steam `libraryfolders.vdf` across all drives to detect and highlight installed games.
* **Global Hotkeys & Audio Chimes:** Toggle mods or trigger instant additions while tabbed into full-screen games with crisp rising/falling audio feedback.
* **Built-In Anti-Cheat Safety Guardrails:** Automatically blocks attachment to known competitive multiplayer executables and refuses to run if active anti-cheat services (EAC, BattlEye, Vanguard, etc.) are detected on Windows.

---

## Installation (Windows 10 / 11 x64)

1. Download the latest **`OpenMod-v0.1.0-win-x64.zip`** from the [Releases](https://github.com) page.
2. Extract the `.zip` archive to a folder on your PC (e.g., `C:\Games\OpenMod`).
3. Run **`OpenMod.exe`** as **Administrator** *(required by Windows to read and write single-player game memory)*.
4. Click **↻ Sync Community Trainers** in the bottom-left sidebar to fetch the latest `.json` profiles.

> **Note on Antivirus Warnings:** Because OpenMod reads and writes process memory for single-player games, Windows Defender or third-party antivirus tools may flag it as a false positive. You can inspect the entire source code right here in this repository or build it yourself from source.

---

## Contributing Trainers

Want to add cheats for your favorite single-player game? You don't need to touch any C# code—just submit a `.json` file via Pull Request to our community database repository:

* **Trainer Database & Schema Guide:** [`openmod-launcher/trainers`](https://github.com)

---

## Building from Source

### Prerequisites
* Windows 10/11 (x64)
* [Visual Studio 2022+](https://microsoft.com) with the **.NET desktop development** workload (.NET 8.0+)

### Steps
1. Clone this repository:
   ```bash
   git clone https://github.com/openmod-launcher/trainers.git
   ```
2. Open `OpenMod.sln` in Visual Studio.
3. Restore NuGet packages (`Reloaded.Memory`, `Reloaded.Memory.Sigscan`) and press **F5** to build and run.

---

## Disclaimer & Fair Use

OpenMod is intended **strictly for offline, single-player games**. Do not use memory-modification tools in online, multiplayer, or competitive games. The maintainers are not responsible for account bans or corrupted save files—always back up your saves before testing new trainers.

---

## Support the Project

OpenMod is 100% free and open-source with no locked features. If you'd like to support ongoing development, optional donations are welcome via GitHub Sponsors.
