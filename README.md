# ARAM Tracker Companion

A Windows app for **ARAM** and **ARAM Mayhem** that goes with [ARAM Tracker](https://aramtracker.com/). It follows your evening, and the window is always about what's going on:

- **Between games.** Who you're chasing this month and by how many points, the evening so far as a climb, what your next game counts for, and the champions to hope for. After two games lost in a row late in an evening, one quiet line on how your evenings tend to go from there, from your own games.
- **Champion select.** It sits beside the League client as a narrow panel, without taking focus, and shows how your champion compares with the bench, what your teammates have and a reroll: each with the points to expect from it on this team, and why. It points out what stands out, and leaves the choice to you. Under the build, what players start with and the order they max your champion's abilities in, and your own last games on that champion, however long ago: what you finished with and how it went.
- **In game.** Panels you can turn on and off, each saying one thing at a glance. **Next item**: the next one in your build, what's left to pay for it with the parts you have, and what the gold on you buys towards it. **Build**: the core, the three items players finish first most often, then the places after it, ticked off as you finish them. Finishing what players finish at a place instead counts too, and any pair of boots counts for the boots. **Skills**: the point to spend now, and the usual order level by level. **Their team**: in a line, how much armor and magic resist they build ("Lots of armor: 3 of 5 build it") with the faces of the ones who do, and what players finish more than usual against teams like it and after the augments you took, with how often. **Augments**, in ARAM Mayhem: the ones you took and the ones taken most with your champion. With **Augment ratings over the game** turned on in Settings (it's off until you do), every augment of the mode too, a tab for each rarity and each rating, rated 1 to 5 by ARAM Tracker by how often it's taken, with a search through them all. **Goals**: the quests and one-game achievements this game moves, as far as the game's own numbers show them. There's no scoreboard, because the game has one. Press Ctrl + Shift + Space during the game to bring the panels over it, and again to put them away. They come in a column on the right, and any of them can be split out of it into a window of its own, to drag anywhere over the game by its title and make wider by its sides: the next item on one side and the skills on the other, say. Over the game and in the window each have their own: over the game starts with the next item, the skills, their team and the augments, so the column fits beside the game, and the window has them all. The switches at their top choose what shows and what's split out, and how see-through they are, up to half, so the game shows through them. A see-through panel goes solid while the mouse is over it, and while it has a skill point for you to spend. **Settings → In game** chooses all of it, for both. It can also go away until the game is over.
- **After the game.** What you scored and where every point came from, the players you passed on the month's board, and the XP, achievements, quests and missions it earned, with the moments that stood out (a quadra kill at 11:39, five kills without dying, who got you most) and in Mayhem the augments you took for the first time. One button copies it as a picture, and an evening's picture names its best moment. If the next champion select has started before the score is in, it shows there.
- **The month, champions and your games.** The race, every champion by the points it gives you, with builds and augments, your augment collection in Mayhem (every augment, the ones you've taken lit), and your evenings game by game, each with a picture to share.
- **With friends.** In a lobby it shows how you do together, the champions you win most on as a pair, and how close you are to the next achievement.
- **Events.** Winter Brawl, class weekends and the others, with your place and the board. In a class weekend it points at the champions that count.
- **Friends and accounts.** What the players you follow came to tonight, which of your League friends are in ARAM or Mayhem right now, and your other Riot accounts behind the avatar.
- **Your games, sent.** Riot doesn't share Mayhem games publicly, so the companion reads each one from your League client when it ends and sends it to your profile. It sends ARAM games too, so ARAM Tracker knows at once that one ended instead of having to check.

The first time it runs, you pick the full app or a minimal one: a small window that only sends your games and stays out of the way of other League apps. Settings changes it later.

To see it all without League or an account, open **Settings → Practice client** and click through a made-up evening, or run it with `--demo` and watch one.

## What it does, and what it doesn't

- It **only reads** from the League client and the game. It sends nothing to either and changes nothing in them: it doesn't pick, swap, trade or import anything for you.
- In game it reads the game's own Live Client Data API (`127.0.0.1:2999`), which Riot provides for apps like this. It also reads the game's own list of kills, multikills and aces, and keeps your highlights from it on this PC for the result, never shown during the game. It never reads the game's memory. It shows over the game only when you press its keys (Ctrl + Shift + Space unless you pick others), which it takes only while a game is played; turn that off under **Settings → In game → Over the game**.
- To sit beside the client it asks Windows where the client's window is. It never moves it.
- It reads your League friend list from the client to show who is in ARAM or Mayhem right now. That stays on this PC: it isn't sent to ARAM Tracker or anyone else.
- It never looks up the name of a player the client hides, such as in a ranked champion select.
- It uploads finished Mayhem and ARAM games only: champions, scores, items, augments, rune pages (ARAM has them, Mayhem doesn't), the Riot IDs of the ten players and, for a game it followed from the start, the order you levelled your abilities in, which it keeps on this PC until the game is sent. When the League client has its own timeline of the game, every player's skill order and what they bought, in order, go with it, for ARAM Tracker's build guides. For an ARAM game ARAM Tracker uses that only to know which game to get from Riot, and what counts is Riot's copy.
- While it runs it tells ARAM Tracker which Riot account is signed in to League, so the website can stop checking that account for games. Turn off **Send finished games** and it stops both.
- When a game starts and ends it tells ARAM Tracker, with the mode and your champion, for **in a game now** on your profile. The website only shows it if you turned on **Show when I'm in a game** in its settings, and forgets it within the hour. Turn off **Send finished games** and it stops too.
- In champion select it sends the Riot IDs of your team to ARAM Tracker and gets back what their public profiles show.
- Champion art comes from Riot's Data Dragon and CommunityDragon. Item prices and recipes, and the armor and magic resist each item gives, come from Data Dragon too, fetched once a day and kept on this PC.
- In a lobby it sends the Riot IDs of the people in it to ARAM Tracker, to show your record with them.
- **Discord status**, only when you turn it on under **Settings → Discord**: your champion in champion select and in game, your score, your place this month, tonight's points, how many are in your party (never who) and a link to your ARAM Tracker profile go to the Discord app on this PC, which shows them to your friends there. Each can be turned off on its own, and Settings shows exactly what your friends see.
- **Report a problem** sends what you write and the app's version, with a picture of the window and the end of the log unless you turn those off.
- To connect, it tells ARAM Tracker your PC's name and the Riot ID League is signed in as, so the page you confirm on can say whether it's yours. Before it's connected it only asks ARAM Tracker for what anyone can see on the website: champions, builds, items and augments.
- Never asks for or stores your Riot username or password, and never sends Riot's sign-in to anyone.
- Your ARAM Tracker login is encrypted by Windows, so only your Windows account can read it.
- All the code is in this repository, so anyone can check exactly what it does.

The window is a [WebView2](https://developer.microsoft.com/microsoft-edge/webview2/) page, Microsoft's Edge runtime that Windows 10 and 11 already have. The page is built into the exe, and it can't reach the network except for pictures: everything it shows comes from the app. Without WebView2 there's no window, but the companion still sends your games from the tray.

## Install

Requires Windows 10 or 11 (64-bit).

1. Download **ARAMTrackerCompanion.exe** from [aramtracker.com](https://aramtracker.com/) or the [latest release](../../releases/latest).
2. Put it in a folder where it can stay, and run it.
3. Windows may warn you because the app isn't signed. Choose **More info → Run anyway**.
4. Press **Connect** in the companion. It opens ARAM Tracker, where you confirm while signed in with Riot, and it finishes by itself. (Or make a code under **Settings → Companion** on ARAM Tracker and type it in.) Champion builds work before you connect, and games you play before then are kept and sent once you do; connecting sends your games and brings your month, quests and friends.

The app then sits in your system tray, and keeps itself up to date (see below). Games you play while it's closed are picked up the next time it runs, as long as they're among your last 20 games and less than 13 days old. Games played on a Riot account you haven't linked yet are kept, and sent once you link it.

## What you download

Download the companion from [aramtracker.com/download](https://aramtracker.com/download), its only home: that address always has the newest version. It's built from the source code in this repository, and the download box there links VirusTotal's scan of the file and its SHA-256, so you can check that what you got is what was released.

## Updates

From version 1.2.0 the companion updates itself. Every half hour it asks ARAM Tracker which version is current. When there's a newer one it downloads it, checks it, and swaps it in at a quiet moment, never during a game or an upload. Your settings, login and waiting games stay where they are. The tray says **Updated to …** when it's done.

Every release is signed with a key that only the maintainer has, and the companion checks that signature and the file's SHA-256 before running anything it downloaded. A file that fails either check is deleted. So even someone who took over the website or this repository couldn't make your companion run their program. Downloads come only over HTTPS, from aramtracker.com.

To update by hand instead, turn off **Update by itself**. The window and tray then offer **Update to …** when one is ready. If the companion is in a folder it can't write to, such as Program Files, it shows the download instead.

Version 1.1.0 and older don't update themselves: download the new version once.

## Uninstall

1. Press **Disconnect** in the companion, under your avatar.
2. Exit it from the tray icon.
3. Delete the exe and the folder `%AppData%\ARAMTrackerCompanion`.

---

Icons: [Heroicons](https://heroicons.com) (MIT). Typeface: [Geist](https://vercel.com/font) (OFL).

ARAM Tracker Companion is an independent project, not endorsed by Riot Games. League of Legends is a trademark of Riot Games, Inc. · [MIT license](LICENSE)
