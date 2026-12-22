# PCC Calypso (Personal Command Center)

A desktop dashboard for running student life from one window. It covers your classes, mail, deadlines, grades, money, habits, focus time, apps and games. It also puts a **floating island** at the top of your screen with your music, next class, timer, files and messages, and it can turn your desktop into a dashboard you design yourself.

Since 3.0 ("Calypso") PCC is a native Windows app (C# and .NET 10, with the dashboard drawn by WebView2), developed and tested on Windows 11. It starts faster and uses a fraction of the memory of the old Electron app. Your data stays on your own computer; the only things that leave it are the ones you switch on (see [What uses the internet](#what-uses-the-internet)).

**Current version:** 3.0.0 "Calypso" · [Download the latest release](https://github.com/BeingPartisan/pcc-desktop/releases/latest) (`PCC-win-Setup.exe`) · **PCC for Android** 1.0.0 is on the same release page (see [PCC for Android](#pcc-for-android)).

---

## Features

The app has six pages, each with tabs along the top. Switch pages from the dock at the bottom (or the icon rail in the Classic look), with **Ctrl+1 … Ctrl+6**, or jump straight to a tab with **Ctrl+K**. Pages and tabs you don't use can be hidden (Settings › Pages and cards).

| Page | Tabs | What it does |
| --- | --- | --- |
| **Today** | | A day dial with your classes and deadlines round the clock, what's on now and next, what's on your plate, the focus timer, budget, habits, attendance and important mail. The cards can be reordered or hidden. |
| **Inbox** | Mail, Chats | **Mail:** IMAP mail sorted by *who sent it*. Label a sender once (Important, Opportunity, For information, Ignore) and their mail is sorted that way from then on. Mail that mentions one of your courses is promoted to Important, and dates in an email can become deadlines in one click. **Chats:** chats with friends who use PCC: whole conversations, unread counts, one-tap phrases, and starting or joining a chat with a code. |
| **Planner** | Tasks, Notes, Flashcards | Tasks and deadlines with a focus timer, notes with bold text, bullets and tick-box checklists, and flashcards with decks. |
| **Uni** | Timetable, Attendance, Results, Evaluation | Weekly timetable; attendance per course against your target; CGPA and SGPA per term on the 7-point scale (O to C, F, AB); and an **evaluation tracker** showing marks scored and lost per course, and what you still need for each grade. |
| **Life** | Money, Habits, Countdowns, Weather | Expenses and budget by category and month; a habit tracker with streaks; countdowns to the dates you care about; the weather and air quality. |
| **Launch** | Apps, Games, This PC | A launcher for websites and apps, optional **workspaces** (sets of sites and apps that open together), a **Games Library** with icons, sizes and tracked playtime, and live CPU, memory, disk and battery. |

**Across the app:**

- **Calypso, the living moon.** PCC's logo is alive. It tumbles while PCC opens and while big changes (a new theme, hiding pages) apply behind it, so you never see a half-drawn screen. It also shows on the island while PCC is busy.
- **Colour themes.** Calypso (near-black and moonlight, the default), Partisan, Midnight, Sakura, Ocean, Forest, Sunset, Classic, Match my wallpaper, or one colour of your own; light, dark or follow Windows. Also: background (blur, solid or your own picture), density, text size, reduced motion, your own logo and app name, and **your picture** next to your name.
- **PCC's voice.** Greetings, empty screens and pop-ups talk like a cheeky friend. Prefer plain words? Settings › Appearance › Keep it simple.
- **Quotes you choose.** Pick any mix of kinds for the island and the Life page (Settings › General): Bhagavad Gita, Bible, faith, tech, games, anime (or one anime by name), funny, wisdom, sports, love and more, or your own.
- **Command palette.** **Ctrl+K** jumps anywhere or runs actions, such as `/note` to capture a note.
- **Global hotkey** to show or hide PCC from any app (set it in Settings), a **tray icon**, and optional **start with Windows**.
- **Backups.** An automatic daily backup (the last 10 are kept), plus one before any import or reset. Export and import all your data as one file.
- **Updates.** PCC checks GitHub Releases at startup and every 30 minutes, and offers a new version with its release notes in a dialog and on the island. Nothing downloads or restarts until you say so.
- **Send feedback** (Settings › About, or "feedback" in the command palette): a bug report or an idea, encrypted on your computer so only the developer can read it.
- **Works offline.** Fonts are bundled. Everything except the items under [What uses the internet](#what-uses-the-internet) works without a network.

### The floating island

A small pill (or a notch) at the top of the screen, above other windows, even while PCC is hidden in the tray. When nothing's going on it stays out of the way; point at it and it opens into tabs:

- **Music:** what's playing in any app, with its cover, controls, a progress bar and synced lyrics.
- **Today:** the date, the focus timer, the weather and your computer's stats.
- **Web, Notifications, Shelf, Clipboard, Launcher, Phone, Call, Agents, Messages and Mail**, each switchable in Settings › Island. The **Shelf** holds files you drop on it (and your screenshots); the **Phone** tab shares files with your phone over Wi-Fi.
- **Pop-ups** for volume, brightness, Caps Lock, battery, Bluetooth and new notifications, a **busy pill** with Calypso while PCC syncs or downloads, and a little **pet** (cat, dog or bunny) that lives on it.

It never takes keyboard focus unless you click into it, and it can hide itself for full-screen or maximised apps.

### Music visualiser

Settings › Island › Music. Shapes that move to whatever your computer is playing, drawn on the wallpaper itself (behind the desktop icons, which stay clickable) or floating over your windows with clicks going straight through. Styles include Bars, Wave, Ring, Nebula, Orbit and Album art. It reads the feel of each song (loudness, bass, beat and tempo) and moves to match. It listens only to measure loudness; nothing is recorded or sent.

### Desktop mode

Settings › Desktop mode. Turns your desktop into a dashboard you design: drag and resize cards anywhere on a grid that covers the whole screen, with one layout per screen. There are 27 widgets, among them the clock and weather, now and next, deadlines, tasks, classes, mail and messages, countdowns, gauges, music, pets, the sun and moon, your own words in quiet type, and photos. Your desktop icons stay on top and clickable, and it pauses while a full-screen window covers the desktop.

### Performance

Settings › Performance (also in the tray menu). **Battery saver**, **Balanced** (the default) or **Best quality** sets the visualiser's frame rate and effects and how often live stats update. **Lighter on battery** switches to Battery saver while unplugged, and **Pause for full-screen apps** stops the visualiser during games and videos. The pane shows what each part of PCC is using right now.

### Sync

Settings › Sync devices. Start syncing on one device, then link the others by scanning a QR code with PCC for Android or by typing the sync code. Tasks, deadlines, evaluations, countdowns, chats and their history, notes, and your name, city and colour stay in step; reading a chat on one device clears it on the others. Changes are encrypted on the device with a key made from the code (which never leaves your devices) and pass through the ntfy.sh relay as scrambled data. Each device keeps a full copy and works offline. Passwords, sign-ins and each computer's own settings are never synced.

### The Deck

PCC for Android can drive your PC, linked by sync (no QR code): a **trackpad**, live typing and keys when the phone and PC share a Wi-Fi network, and **media keys and actions** (lock, show desktop, focus timer, screenshot to the phone, mute, sleep, shut down) from anywhere. Your PC can switch it off in Settings › Sync devices.

### Evaluation in Word

On the Evaluation card, **Export to Word** saves every course's pattern (components in date order, marks, dates, time and place). **Import from Word** reads such a file back, course by course, with a preview first.

### Messages

Short messages between copies of PCC, in **Inbox › Chats**.

- **Channels.** One person creates a channel and gets a code like `PCC-XXXX-XXXX-XXXX-XXXX`; others join with it.
- **One-tap messages** ("Thinking of you", "Call me when you're free"), editable.
- **Focus status** (optional, per channel) and **shared countdowns** that count down on everyone's island.
- **Announcements** from the developer, signed so PCC ignores fakes.

Messages travel through [ntfy.sh](https://ntfy.sh), a public relay, and are not encrypted beyond the connection itself. Treat a channel like a postcard: fine for "call me" or "class moved", not for anything private.

### PCC for Android

PCC on your phone (Android 8 and later; built and tested on Android 16). Its source is in `android-app/`.

- **Today:** a day dial with your classes and deadlines, peeks at chats, mail and attendance, what's on your plate, and your countdowns.
- **Classes:** today as a timeline, the week at a glance, and attendance per course with "what if I skip or attend N more". From Digiicampus; sign-in happens on the university's own page, and PCC never sees the password.
- **Plan:** a week strip, deadlines by day, tasks, and your **notes** with an editor (they stay in step with your PC).
- **Chats, Mail** (read-only Gmail with an app password, encrypted with Android's keystore) and **Settings** as tiles.
- **The Deck:** see [The Deck](#the-deck), plus your PC's **Shelf**: download its files to your phone and send photos, files and text back.
- **Home-screen widgets:** Deck, Today (a live countdown to your next class), Notes & deadlines, Attendance and Countdown.
- **The island:** your next class as an Android 16 Live Update in the status bar capsule (realme's Live Alerts and similar).
- **Listening in the background:** messages and files from your PC arrive the moment they're sent, with the app closed.
- **Updates:** the app checks PCC's GitHub releases and offers a newer `PCC-Android-x.y.z.apk` on Today.

**Installing:** download `PCC-Android-x.y.z.apk` from the [latest release](https://github.com/BeingPartisan/pcc-desktop/releases/latest) on your phone, open it, and allow your browser or files app to install apps when Android asks. Updates install over it, keeping everything.

### Digiicampus sync (NLSIU only)

PCC can sign in to `nls.digiicampus.com` using the university's own login page, then pull dated class sessions, rooms, cancellations, holidays, attendance and declared results. PCC never sees your password: it keeps only the session the site gives it after you sign in, which lasts about a week. When synced, the real timetable replaces the manual weekly grid.

This depends on a website PCC doesn't control. If Digiicampus changes, sync may break until PCC is updated. It won't work for other universities without code changes.

---

## Installing (for users)

1. Go to [Releases](https://github.com/BeingPartisan/pcc-desktop/releases/latest) and download **`PCC-win-Setup.exe`**.
2. Run it. It installs for your account only (no admin rights) and fetches Microsoft's .NET 10 Desktop Runtime if your PC doesn't have it yet.
3. Windows will probably show **"Windows protected your PC"** because the app isn't code-signed. Click **More info → Run anyway**. This is normal for a self-published personal app.
4. Open **Settings** to set up the parts you want: Mail (your address and an **app password**, not your normal password; for Gmail, turn on 2-Step Verification first), Digiicampus, the island, Desktop mode, sync and your phone.

**Coming from PCC 2.x?** Nothing to do: 2.x updates itself to 2.11, which installs PCC Calypso, opens it and steps aside. Your data, settings, sync, messages and "Start with Windows" all come across, and the old app removes itself.

### Where your data lives

Nothing personal is stored in this repository or inside the installer. Every install starts empty.

- The app is installed in `%LOCALAPPDATA%\PCC`; your data, settings and backups are in `%APPDATA%\PCC` (backups in its `backups` folder, which Settings › Data opens).
- Passwords and sign-ins (the mail app password, the Digiicampus session, the sync code) are encrypted with Windows' own data protection for your user account. They are never written in plain text.
- Uninstalling (Settings › Apps) doesn't delete your data folder. Use **Settings › Data** to export your data before moving to a new PC.

### What uses the internet

PCC has no account and no server of its own. These features contact other services, and only when you use them:

| Feature | Contacts | What is sent |
| --- | --- | --- |
| Mail | Your mail provider (IMAP) | Your sign-in; mail is read, never changed, and stays on your computer |
| Digiicampus sync | `nls.digiicampus.com` | Your session, to read timetable, attendance and results |
| Sync and the Deck | `ntfy.sh` | Your synced items and Deck commands, end-to-end encrypted with your sync code; the relay only sees scrambled data. The Deck's trackpad and the Shelf use your own Wi-Fi |
| Messages | `ntfy.sh` | The messages you send, shared countdowns, your focus status if you share it, and the channel names you listen on |
| Feedback | `ntfy.sh` | The report you write, encrypted; your PCC and Windows versions; the activity log only if you tick it |
| Fresh quotes | `dummyjson.com`, `zenquotes.io`, `api.quotable.kurokeita.dev`, `vedicscriptures.github.io`, `bible-api.com`, `api.animechan.io` (only the kinds you pick) | Nothing about you (for one anime, its name); can be switched off |
| Weather | `open-meteo.com` | The city you entered |
| Lyrics | `lrclib.net` | The song title and artist, when Lyrics is on |
| Currency in the island's Sum box | `api.frankfurter.app` | Nothing about you |
| Updates | GitHub Releases | Nothing about you |

The music visualiser listens to your computer's own sound output to measure loudness. That stays on your computer.

---

## Development

### PCC Calypso (Windows), in `windows-app/`

Needs the [.NET 10 SDK](https://dotnet.microsoft.com) and, for installers, the [Velopack](https://velopack.io) packer (`vpk`, the same version as the Velopack library in `Pcc.App.csproj`).

```powershell
cd windows-app
dotnet build Pcc.App
dotnet test Pcc.Tests
```

Run a test copy next to an installed PCC (its own data folder, so nothing of yours is touched):

```powershell
.\Pcc.App\bin\Debug\net10.0-windows10.0.19041.0\PCC.exe --dev --data .dev-data
```

`build.ps1` runs the tests, publishes and packs an installer: `.\build.ps1` makes a **test** channel build (`releases\test\`, never offered to users); `.\build.ps1 -Channel win` makes the real one. The dashboard's pages are in `renderer/` and are copied in at build time.

### Building PCC for Android

Needs Java 21 (Eclipse Temurin) and the Android SDK (command-line tools, `platforms;android-36`, `build-tools;36.0.0`, `platform-tools`); Android Studio isn't required. `android-app/android/local.properties` points at the SDK.

```bash
cd android-app
npm install
npm run install-phone     # build a test version and install it on a phone connected by USB (USB debugging on)
```

The version is `version` in `android-app/package.json`. Release builds are signed with a key kept outside the repository: `android-app/android/keystore.properties` (not committed) names the keystore and its password. **Back up the keystore and its password.** Android installs an update only if it's signed with the same key.

### Publishing a release

Releases go to this repo's GitHub Releases; installed copies of PCC check there for updates.

**One-time setup:** create a GitHub Personal Access Token (classic) with the `repo` scope (GitHub → Settings → Developer settings → Personal access tokens). It's used only on your machine and never shipped inside the app.

**Every release:**

1. Bump `<Version>` in `windows-app/Directory.Build.props` (and `version` in `android-app/package.json` for a new Android release).
2. Add a `### x.y.z` section at the top of the [changelog](#changelog); it becomes the release notes.
3. Commit and push.
4. In PowerShell, set the token and run the release script:

   ```powershell
   $env:GH_TOKEN="paste_your_token_here"
   npm run release:3
   ```

   It builds PCC Calypso (real channel), the 2.11 bridge (from the `bridge-2.11` branch, so old 2.x copies can move over) and the signed Android app, and uploads them all to one **draft** release. It stops before uploading anything if the code isn't committed and pushed. `--dry` builds and lists the files without uploading.
5. On GitHub, open the draft, check its files and notes, and click **Publish release**. Drafts never reach users.

> **Note:** anyone who installed PCC from this repo receives every release you publish. Test a build before you publish its draft.

---

## Project structure

```
pcc-desktop/
├── windows-app/        # PCC Calypso, the Windows app (C#/.NET 10)
│   ├── Pcc.App/        #   the app: tray, dashboard window (WebView2), the island (Island2/),
│   │                   #   Desktop mode and visualiser (Wallpaper/), taskbar, updates
│   ├── Pcc.Core/       #   data, sync, messages, mail, Digiicampus, Word documents
│   ├── Pcc.Tests/      #   tests
│   └── build.ps1       #   build, test and pack an installer
├── renderer/           # the dashboard's pages (HTML, CSS, JS), shared by the app:
│   ├── index.html      #   app shell and pages
│   ├── js/             #   one module per feature (calypso.js is the living logo)
│   ├── css/, fonts/    #   styles and bundled fonts (Geist, Geist Mono, Instrument Serif; OFL)
│   ├── island/         #   PCC 2.x's island page (3.0 draws its island natively)
│   ├── visualizer/     #   the music visualiser
│   └── desktop/        #   the Desktop mode board
├── android-app/        # PCC for Android (Capacitor): www/ is the app's pages,
│                       #   android/ the Android project with PCC's native parts
│                       #   (Digiicampus sign-in, island, listening, Deck, widgets, Shelf)
├── scripts/            # release-3.js (npm run release:3)
├── assets/             # the app icon
└── main.js, *.js       # PCC 2.x (Electron), kept for the 2.11 bridge that moves 2.x users over
```

---

## Changelog

### 3.0.0
**PCC Calypso.** PCC is rebuilt as a native Windows app, with a new name, a new face and a new look. It starts faster and uses a fraction of the memory, and everything you had comes with you.
- **Moving is automatic**: PCC 2.x updates itself to 2.11, which installs PCC Calypso, opens it and steps aside. Your data, settings, sync, messages and "Start with Windows" all come across, and the old app removes itself. Nothing to click.
- **Calypso, the living moon**: PCC's new logo is alive. It tumbles while PCC opens and while big changes (a new theme, hiding pages) apply behind it, so you never see screens half drawn. It thinks on the island while your timetable syncs, fills like a moon during a download or a focus session, and sleeps late at night.
- **The Calypso theme**: near-black and moonlight, now the default for everyone (once; your own choice sticks after that). Every theme gets a calmer night look.
- **A new look**: the "Moon and lamp" design. Today has a day dial with your classes and deadlines, the pages slide in from a dock at the bottom, and Settings opens over PCC with search.
- **The island, redrawn**: smoother and sharper, with tabs for music, notifications, the shelf, your phone, calls and agents, a pet, lyrics, and pop-ups that don't get in the way.
- **Desktop mode you design**: drag and resize cards anywhere on your wallpaper, one layout per screen, with 27 widgets (clocks, weather, sky, ping, your words in quiet type, pets and more).
- **The Deck**: your phone controls your PC, linked by sync with no QR code. Trackpad, typing and keys on the same Wi-Fi; media keys, lock, sleep, screenshot and more from anywhere.
- **Your picture** instead of a letter, and a new name everywhere: PCC Calypso.
- **Quotes you choose**: pick any mix of kinds (Settings › General): Bhagavad Gita, Bible, faith, tech, games, anime (or just Naruto), funny, wisdom, sports, love and more, or your own.
- **Tidier note checklists**: Backspace on an empty to-do removes it, and Enter makes a fresh one in the right place.
- **Send to phone, and the Shelf on your phone**: drop files on the island and they reach your phone; your phone can open the PC's Shelf, download files and send files back.

**PCC for Android 1.0.0** (`PCC-Android-1.0.0.apk`, same release):
- **The new look**: Moon and lamp on the phone too, with a floating dock, the day dial on Today, Classes with a week view and attendance "what if", Plan with a week strip, Chats, and Settings as tiles. Calypso plays when PCC opens.
- **The Deck**: a trackpad, keys and actions for your PC, right in the middle of the dock.
- **Home-screen widgets**: Deck, Today (a live countdown to your next class), Notes & deadlines, Attendance and Countdown.
- **Notes**: your PC's notes on your phone, with an editor; they stay in step both ways.
- **Listening in the background**: messages and files from your PC arrive with the app closed.

### 2.11.0
- **Ready for PCC 3.0**: when PCC 3.0 comes out, this version moves you to it by itself. It downloads 3.0, closes, installs it and opens it, and 3.0 brings across all your data, settings, sync and "Start with Windows", then quietly removes this version. Nothing to click.
- **Aesthetic widget pictures take less room**: new pictures are shrunk to screen size, so the widget can't fill up PCC's storage.

### 2.10.1
- **Mark all as done** in the mail inbox: one click clears everything the current tab shows (with its filters). Each one can still be brought back with Show done.
- **Unread only**: a new inbox filter that shows just the mail you haven't opened yet.
- **Desktop mode follows light mode**: with PCC in light mode, Desktop mode's cards turn frosted white with dark text. The island stays dark.
- **PCC for Android 0.3.1**: Mark all as done on the mail page too. Plus a small surprise.

### 2.10.0
- **Fixed: sync stays on after a restart.** The PC could forget it was linked every time it started, until you joined again (it read the saved sync code before Windows was ready to unlock it).
- **Six pages instead of ten**: Today; Inbox (Mail, Chats); Planner (Tasks, Notes, Flashcards); Uni (Timetable, Attendance, Results, Evaluation); Life (Money, Habits, Countdowns, Weather); Launch (Apps, Games, This PC). Tabs along the top, Ctrl+1 to Ctrl+6, and Ctrl+K jumps straight to a tab.
- **Hide what you don't use**: Settings > Pages and cards hides pages (Today, Inbox and Uni always stay) and single tabs, and they disappear everywhere: Today, the island, Desktop mode, Ctrl+K and pop-ups. "Remember the last tab" opens each page where you left it.
- **Link a phone with a QR code**: Settings > Sync devices > Link a phone shows a QR code (blurred until you press Show). Scan it from PCC for Android and confirm. Typing the code still works.
- **Your messages are yours everywhere**: something you send from your PC shows as You on your phone (and the other way round), with no badge or notification. Your linked devices work out a shared, private "it's me" id from the sync code.
- **Chat history syncs** between your own devices (the last 300 messages), so a newly linked device has your conversations. Each message keeps the relay's own id, so nothing appears twice.
- **Read on one, read on all**: reading a chat on one device clears it on the others. Chatting on your PC no longer buzzes your phone, and a phone notification goes away once you've read the chat on the PC.
- **PCC for Android 0.3.0**: scan the QR code to link; colour themes; PCC's voice (or Keep it simple); Sounds and actions, with charger and battery sounds even while PCC is closed; More > Notifications (chats, nudges, each chat on or off, quiet hours); the chat fixes above; a fixed crash in Today's mail card; and Android's back button works now: it closes a chat, goes to Today from any page, and on Today puts PCC away. Plus a few small surprises.

### 2.9.0
- **PCC got a personality**: greetings, empty screens, pop-ups, settings and the island now talk like a friend: cheeky, a bit sarcastic, quick to roast you when you slack and to hype you up when you deliver. Information always comes first. Prefer it plain? Settings > Appearance > Keep it simple.
- **Colour themes** (Settings > Appearance): Partisan, Midnight, Sakura, Ocean, Forest, Sunset, Classic and Match my wallpaper, each in dark and light, with tinted backgrounds, a second colour, and warning colours (overdue, urgent, soon) that never blend into the theme. Custom keeps a single colour of your own. Partisan is the default on a new PC.
- **Settings, redone**: a bigger window with a search box that finds any setting on any page, icons and groups in the list (You, On your screen, Connected, This PC, Help), and each page split into tidy cards. Clearer names too: Pages and cards, Desktop mode, Digiicampus, Sync devices, Data and backups.
- **Sounds and actions** (Settings > Sounds): make PCC react when things happen. Pick a moment (charger plugged in or out, battery low or full, a task or all tasks done, a deadline ticked, the focus timer ending, a habit streak reaching 7, 10 or 30 days, a new message, a class in 5 minutes, the first open of the day) and what happens: one of seven built-in sounds or any audio file of your own, confetti, the island celebrating, or a notification. With volume and quiet hours.
- **The island moves with the music**: while something plays, a look moves softly behind the track name on the island, and when the island has shrunk to its small handle (over a maximised window), the handle itself becomes the visualiser, with no black behind it. Three looks: **Wave** (the default), **Bars** and **Glow** (coloured light breathing out like smoke). Colours come from each song's album art (or your accent colour, or a slow rainbow), and it gets a little bigger when the song drops. The new wave button in the island's music row turns it on and off; the look and colours are in Settings > Island > Music.

### 2.8.2
- **Bring back a ticked deadline**: under Deadlines (and on the phone's Tasks page), **Show done** lists the ones you've ticked off, with **Restore** to put one back. It syncs like any other change.
- **PCC for Android 0.1.2**: deadlines due today show on the island from midnight by default (or 7 to 10 AM, your choice), so a late night still sees what's due.

### 2.8.1
- **PCC for Android 0.1.1**: deadlines and tasks on the island. Deadlines due today show from the morning with a **Done** button, tomorrow's from the day before (from the morning or as late as 8 PM, your choice), then overdue ones and (if you turn it on) high-priority tasks. Classes still come first. **Hide** puts the island away for 3 or 4 hours, then it comes back by itself. All of it is adjustable in More > Island.
- **Android**: typing is no longer interrupted when something updates in the background.
- **Loading placeholders**: on PC and Android, pages show a soft outline of what's coming while classes, attendance, mail and weather load, instead of empty space.

### 2.8.0
- **PCC for Android 0.1.0** (on the same release): Today, classes and attendance from Digiicampus, tasks and deadlines, the island as an Android 16 Live Update, messages with notifications, read-only mail, sync with PCC on your computer, and update checks.
- **Sync between your own devices** (Settings > Sync): tasks, deadlines and their ticks, evaluation patterns and marks, countdowns, message channels, notes, and your name, city and colour, end-to-end encrypted with a sync code.

### 2.7.1
- **A new welcome** for new computers: eight short steps (restore a backup from another computer, you, your colour, classes, mail, your desktop, friends and start-up) and a 20-second tour. New installs start with an empty task list.
- About now says who made PCC.
- **Performance** settings: Battery saver / Balanced / Best quality, Lighter on battery, Pause for full-screen apps, a live "what PCC is using" readout, and a tray quick switch. Live stats no longer start a PowerShell process for each reading.
- Live network speed on the dashboard, from the media helper.
- Desktop mode and the visualiser come back after sleep, hibernate and unlocking, and retry at sign-in.
- The over-windows visualiser no longer disappears with an auto-hiding taskbar (maximised windows were taken for full-screen ones).
- Dashboard: deadlines and tasks first, a compact class list, overdue deadlines in red; cards no longer stay invisible when it starts behind a window.
- A tick to mark deadlines done; evaluation deadlines now appear in the app as soon as courses load.
- Evaluation: components in date order, **Export to Word** and **Import from Word**.

### 2.7.0
- **Desktop mode** (Settings → Desktop): a PCC dashboard on the wallpaper with frosted-glass cards, a class timeline, tasks, deadlines, a week strip, mail and messages, countdowns, system gauges, weather, at-a-glance stats and what's playing. Leaves room for desktop icons on the left, right or both sides.
- **Visualiser over windows**: it can float over everything, see-through and click-through; switch from the island, the tray menu, Settings or Ctrl+K.
- The visualiser and Desktop mode now work at the same time (the wallpaper layer keeps both).

### 2.6.1
- **Bars and wave rebuilt** on the classic desktop-visualiser model: a raw, unsmoothed spectrum shown through a fixed loudness window (with very slow self-calibration), instant rise and quick fall, redrawn every frame. Quiet parts look quiet and drops jump.
- The mood reacts to a drop within about a second.
- Bars that jump hard light up and fade; mirrored layout with peak caps.
- **Bars and wave stand:** just above the taskbar, or on the screen's bottom edge.

### 2.6.0
- **Music visualiser** on the wallpaper, behind the desktop icons: Bars, Wave, Ring, Nebula, Orbit and Album art, reacting to the energy, bass and beat of each song.
- **Island:** music bars and the album cover; shrinks to a handle while PCC itself is in front; "Hide 30 min" and "Hide 2 hours", with "Show the island now" in the tray menu.
- The PCC icon is the default logo.

### 2.5.0
- **Messages page** on the rail, with an unread badge. Chats are no longer buried in Settings.
- **Feedback button** (the star) at the bottom of the rail.
- **What's new:** after an update, a card shows what changed, with buttons to try each thing.
- **Island messages:** every unread message is listed, clicking one replies on its chat with the conversation above the box, and replying clears that chat's messages.
- **"To you" mail tags** and a "To you only" filter, for mail sent to you personally rather than to a list.
- **Import schedule** on the Evaluation card: paste a table of dates, components and courses; short course names are matched and marks can be left blank.
- **Fix:** the Digiicampus sign-in no longer has to be repeated after every restart.

### 2.4.1
- **Mail:** a refused sign-in now explains why and what to do, Settings checks the sign-in as soon as you save, and the Mail pane has app-password instructions.
- **Island:** it opens only after the pointer rests on it, so passing over it to reach a browser tab does nothing and clicks go through. New **Shrink** option turns it into a small handle while another app's maximised window is in front.

### 2.4.0
- **One-tap messages** on the island, with phrases you can edit.
- **Focus status:** optionally show the people in a channel when your focus timer is running.
- **Countdowns** on the Life page and the island, private or shared with a channel.
- **Send feedback:** bug reports and ideas go to the developer, encrypted, from inside the app.
- Releases now include the blockmap file, so updates download only what changed (a few MB instead of the whole installer).

### 2.3.0
- **Messages** between copies of PCC: shared channels joined with a code, and signed announcements from the developer.
- **Island:** a text box for quick notes, tasks and messages; rows for incoming messages and app updates; a soft break reminder; workspace buttons.
- **Workspaces** on the Launch page: sets of Quick launch items that open together. Off until you set one up.
- **New update flow:** an in-app dialog with release notes, a check every 30 minutes, and Download / Restart on the island.
- Quotes are topped up from the internet and show their author. This can be switched off.
- First-run welcome for new installs.

### 2.2.1
- **Floating island:** an always-on-top bar with the focus timer, current or next class, what's playing and important mail. It can hide while another app is full screen or maximised.

### 2.2.0
- **New Inbox page.** It replaces the old keyword-based mail scan. Mail is sorted by sender label, and new senders are listed separately until you label them.
- Course tags come from the synced course list, and a course mention promotes an email to Important.
- Dates found in emails can be added to Deadlines in one click.
- New Mail card on Today, and notifications for new important mail.
- Mail scans fetch only unseen messages, every 15 minutes.
- Academics: grades are coloured on the 7-point scale, each mark has a note showing how far it is from the next grade, and SGPA bars are drawn against the full scale.
- **Evaluation tracker** on Academics: you enter each course's components (or paste them from the course page) and it shows the marks still needed for each grade. Dated, unmarked components appear in Deadlines.

### 2.1.0
- **New Academics page:** attendance and declared results synced from Digiicampus, CGPA, SGPA per trimester, and an attendance chip on Today.
- Charts: spending by category and by month. Habit streaks, current and best.
- Appearance and layout settings: theme, accent, background, density, text size, reduced motion, custom logo and name, start page, and 24-hour clock. You can also reorder or hide Today's cards and the rail pages, and set focus and break lengths.

### 2.0.0
- **Full redesign.** The app now has an icon rail with pages, a new visual style and bundled fonts, and the code is split into CSS and JS modules.
- **Digiicampus timetable sync,** plus an in-app editor for the manual timetable.
- Tabbed Settings (General, Timetable, Mail, Data, About), a version display and a manual update check.
- Games scan and system vitals now run only when their page is open.
- Personal sample data is replaced with generic placeholders.

### 1.2.0 (and Electron 45 upgrade)
- Upgraded to Electron 45, electron-builder 26 and electron-updater 6.8, and fixed security advisories in dependencies.
- Start at login, launching hidden in the tray.
- Data export and import, plus daily automatic backups (the last 10 are kept).
- Console panel with the live log, and a configurable global hotkey.
- Fixes: external links open in your browser, launch failures are reported, dates use local time, and the Pomodoro timer runs off the clock.
- Performance: async games scan with cached sizes, paused vitals while hidden, lighter mail scan, and non-blocking font loading.

### 1.1.0 / 1.0.2
- Auto-updater handles both "update downloaded" and "no update available".

### 1.0.1
- Fixed packaging so that `node_modules` are included in the installer.

### 1.0.0
- First Electron release: tray icon, native notifications, live system info, quick launcher, games library, IMAP mail scan with an encrypted password, and auto-updates.

---

## License

MIT © Ansh (Partisan)
