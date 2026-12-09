# ARAM Tracker Companion

A small Windows app that sends your finished **ARAM Mayhem** games to your [ARAM Tracker](https://aramtracker.com/) profile. Riot doesn't share Mayhem games publicly, so the companion reads them from your League client after each game and uploads them for you.

## What it does, and what it doesn't

- Only tracks ARAM Mayhem. Normal ARAM and other modes are ignored.
- Only reads **finished** games from the League client. It never touches a game in progress.
- Uploads only game results: champions, scores, items, augments and the Riot IDs of the ten players.
- Never asks for or stores your Riot username or password.
- Your ARAM Tracker login is encrypted by Windows, so only your Windows account can read it.
- All the code is in this repository, so anyone can check exactly what it does.

## Install

Requires Windows 10 or 11 (64-bit).

1. Download **ARAMTrackerCompanion.exe** from [aramtracker.com](https://aramtracker.com/) or the [latest release](../../releases/latest).
2. Put it in a folder where it can stay, and run it.
3. Windows may warn you because the app isn't signed. Choose **More info → Run anyway**.
4. Sign in to ARAM Tracker, go to **Settings → Companion** and press **Connect the companion**.

The app then sits in your system tray, and keeps itself up to date (see below). Games you play while it's closed are picked up the next time it runs, as long as they're among your last 20 games and less than 13 days old. Games played on a Riot account you haven't linked yet are kept, and sent once you link it.

## What you download

Every release is built by GitHub from the source code in this repository, never on someone's PC. Each release lists the exe's SHA-256, and GitHub attests that the file was built here from that tag. With the [GitHub CLI](https://cli.github.com/) you can check it yourself:

```
gh attestation verify ARAMTrackerCompanion.exe -R ARAMTracker/Companion
```

## Updates

From version 1.2.0 the companion updates itself. Every half hour it asks ARAM Tracker which version is current. When there's a newer one it downloads it, checks it, and swaps it in at a quiet moment, never during a game or an upload. Your settings, login and waiting games stay where they are. The tray says **Updated to …** when it's done.

Every release is signed with a key that only the maintainer has, and the companion checks that signature and the file's SHA-256 before running anything it downloaded. A file that fails either check is deleted. So even someone who took over the website or this repository couldn't make your companion run their program. Downloads come only over HTTPS, from aramtracker.com and GitHub.

To update by hand instead, turn off **Install updates by themselves** in Settings. The window and tray then offer **Update to …** when one is ready. If the companion is in a folder it can't write to, such as Program Files, it shows the download instead.

Version 1.1.0 and older don't update themselves: download the new version once.

## Uninstall

1. Press **Disconnect account** in the companion.
2. Exit it from the tray icon.
3. Delete the exe and the folder `%AppData%\ARAMTrackerCompanion`.

---

ARAM Tracker Companion is an independent project, not endorsed by Riot Games. League of Legends is a trademark of Riot Games, Inc. · [MIT license](LICENSE)
