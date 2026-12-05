# Build Ledger

**A portable drafting desk for characters, worlds and games.** Collect ideas, give them a home in a project, keep them in order, connect them, and never lose a discarded draft.

Windows desktop app (WPF, .NET 9). Everything lives next to the exe, so the whole thing fits on a USB stick.

**Get it:** download `BuildLedger.exe` from [the latest release](https://github.com/mugen89/Build-Ledger/releases/latest), put it in any folder you can write to, and run it. It keeps itself up to date. The exe isn't code-signed, so the first time Windows may say it "protected your PC": choose **More info → Run anyway**.

![Home](docs/screenshots/home.png)

## What it does

**Projects and sections**
- Every project has sections for Characters, Props, Locations, Narrative, Storyboards, Styles, Prompts and Notes, plus a project-wide **Files** area, a **Story** outline and **Boards**.
- **Add sections of your own**, such as Scenes, Quests or Factions: start from a ready-made one or one from another project, then pick its icon and color, the parts its entries have (details sheet, notes, gallery, storyboard, AI prompts, history) and its own fields.
- An **Inbox** holds loose thoughts. Capture from Home or the Inbox (Ctrl+Shift+N), then move them into a project when they're ready.
- Entries are ordered by **drag and drop**. Each one also has a status (Idea → Draft → In progress → Review → Done), a 5-star rating, tags and pinning.

**Characters (and every other entry)**
- **Bio maker**: field templates for characters, props, locations, story beats and styles. Add your own fields, reorder them, or save the layout as a new template.
- **Gallery** with collections (Art, References, Sketches…):
  - Drag files in from Explorer or a browser, or paste with Ctrl+V.
  - Drag to reorder, or drag a file out to Explorer.
  - Select pictures with a click, Ctrl/Shift+click, a dragged box or Ctrl+A, then move, rename (F2), copy or delete (Del) them together. Double-click opens one.
  - Move pictures between tabs and folders by dragging them onto a tab or folder.
  - Pick a cover image and add captions. The picture on top of an entry is one click (or a drop) away from being swapped.
- **Folders** inside a gallery (for example *Scenes / Act I*): nest, rename and move them, and open any of them in Explorer.
- **Notes** in Markdown with Write / Split / Preview modes and checklists. An entry holds as many notes as you like (backstory, voice, design tasks…), each with its own title; drag them into any order.
- **History**: automatic snapshots that you can restore at any time.

**Story and storyboards (for narrative games)**
- A **Story** tab in every project:
  - **Outline** lanes (acts, chapters, routes) with cards for beats, scenes, choices, endings, twists, gameplay moments and open questions.
  - A **Flow** canvas where cards connect into branches; the labelled arrows leaving a choice are its options.
- **Templates** to start from: three acts, a branching game story, Save the Cat!, the Hero's Journey, the story circle, Kishōtenketsu, a quest, a mystery.
- A **brainstorm panel**: question decks, "what if" prompts made from your own characters and places, twist dice, and a brain dump that turns each line into a card.
- **Copy for AI** puts your outline and a request (find plot holes, suggest player choices, design endings…) on the clipboard for any AI chat. Nothing is sent anywhere by the app.
- **Storyboards** on Storyboard and Narrative entries (or any entry, via "Start a storyboard"):
  - Panels with a picture, shot, camera move, action, dialogue, sound, timing and transition.
  - An **animatic** player.
  - A shot list you can copy as a Markdown table.

**Connections and links**
- Obsidian-style **`[[links]]`**: start typing `[[` for autocomplete, and Ctrl+Click a link to open it. Backlinks appear automatically under "Linked from".
- **Connections** with labels (e.g. *Kael → protects → Seraphine*).
- **Boards**: canvases per project, either automatic (every entry) or hand-picked.
  - Drag cards around, connect them by dragging the ● handle, add sticky notes, and use the spotlight to see what touches what.
  - The pull-out **tray** lists entries, files and story cards that are not on the board yet: drag them on, or drag a card back onto the tray to take it off.
- **Renaming** an entry rewrites its `[[links]]` everywhere, then lists plain-text mentions so you can choose which ones to change too.

**Images**
- Lightbox viewer with a filmstrip.
- **Reference windows**: pull pictures, or an entry's sheet, out of the app into a window that stays on top of other apps. Click a picture's pull-out button, press P, or drag it out onto the desktop. Flip it, grey it out, zoom, or make it see-through.
- **Rename** pictures and files in place (F2); notes that embed them follow the new name.
- Built-in **image editor**:
  - Crop with aspect presets (1:1, 4:5, 2:3, 16:9…), rotate and flip.
  - Adjust exposure, brightness, contrast, saturation, warmth and vignette, or apply a filter.
  - Resize.
  - Save as a copy, or replace the original (the original goes to Discards).

**AI prompts**
- A **prompt library** across all projects, plus "Make an AI prompt" built from a character's bio.
- `{{variables}}` you fill in before copying.
- Model, parameters, seed and negative prompt fields, a copy counter, and a Results gallery for the images you got back.

**Tags, stamps and housekeeping**
- `#tags` work across projects, entries and files. Rename, recolor or merge them.
- **Stamps** are customizable rubber stamps for entries and files: *Approved · 2026-12-05*, *Final*, *AI · {date}*, *Draft #{n}*… Tokens: `{date}` `{time}` `{datetime}` `{year}` `{month}` `{day}` `{weekday}` `{week}` `{user}` `{project}` `{entry}` `{kind}` `{file}` `{collection}` `{n}` `{rand}`.
- **Discards**: nothing is deleted right away. Discarded entries, files and projects wait in Discards (their files move to `Vault\_Discards`) until you restore them or delete them for good (they go to the Recycle Bin). Ctrl+Z brings back the last thing deleted.
- **Quiet deleting** (the moon next to Discards) skips the "are you sure?" questions and "Deleted" notes while you clean up.
- Imported files can be **renamed automatically** with the same tokens, e.g. `{entry}_{date}_{n:000}`.

**Quality of life**
- **Scrambles** (Ctrl+Shift+S): a scratch drawer on every page for loose ideas, snippets and files (kept in `Vault\_Scrambles`), grouped into sections you make. Drag things out of it onto entries, galleries, boards, storyboards or story lanes.
- **Command palette** (Ctrl+K): search everything, run commands, or create an entry by typing a name that doesn't exist yet.
- Back and forward history (Alt+←/→), project shortcuts (Ctrl+1…9), and recent and pinned items on Home.
- **11 themes**, from deep greens to pure black, plus light, neon and calm ones. You can also override the accent color and set the interface scale, writing font and size, or add your own themes as JSON.
- Backups: an automatic database backup on start (old ones are rotated out) and a one-click full zip of the database and vault.
- **Updates itself** from GitHub releases with one click, and your data carries over between versions (see [Updating](#updating)).

## Screenshots

| | |
|---|---|
| ![Character](docs/screenshots/character.png) | ![Board](docs/screenshots/board.png) |
| ![Gallery](docs/screenshots/gallery.png) | ![Image editor](docs/screenshots/image-editor.png) |
| ![Themes](docs/screenshots/themes.png) | ![Command palette](docs/screenshots/command-palette.png) |

## Where your work lives (two stores, one portable folder)

```
BuildLedger.exe
Data\
  ledger.db            ← the standard database (SQLite): order, links, tags, stamps, history, search
  settings.json
  Themes\*.json        ← your custom themes
Vault\                 ← the folder database: your files in ordered folders + Markdown copies
  _Inbox\
  _Prompt Library\
  _Scrambles\          ← the scratch drawer: snippets (.md) and loose files
  _Discards\
  Ashen Crown\
    Ashen Crown.md
    01 Characters\
      Kael Varn\
        Kael Varn.md   ← YAML front matter + bio + notes, [[links]] intact
        Art\Kael Varn.png
        References\...
        Scenes\Act I\...  ← your own gallery folders
    02 Props\ 03 Locations\ 04 Narrative\ 05 Styles\ 06 Prompts\ 07 Notes\
    08 Storyboards\
      Opening — Ashfall\
        Opening — Ashfall.md
        Panels\...     ← storyboard pictures
    _Story.md          ← the story outline as Markdown
    _Project Files\Images\ Docs\ Audio\ ...
Backups\
```

- Paths are stored **relative** to these folders. Copy or move the whole folder anywhere (another drive, a cloud folder, a USB stick) and it keeps working.
- The **Vault** is plain folders and Markdown, so you can open it directly as an **Obsidian vault** or browse it in Explorer. Folder names follow your entry titles and section order.
- If the exe sits in a folder you can't write to (like Program Files), Build Ledger stores data in `%LOCALAPPDATA%\BuildLedger` and tells you so in Settings → Data.

## Run it

**From source** (needs the [.NET 9 SDK](https://dotnet.microsoft.com/download) on Windows 10/11):

```powershell
dotnet run --project src/BuildLedger.App
```

The first start opens an empty ledger with a short welcome note in the Inbox. To explore a ready-made example, use "Load a demo project" on Home (or start with `--demo`).

**Portable build:**

```powershell
./publish.ps1                                  # one self-contained BuildLedger.exe (~60 MB, no .NET needed)
./publish.ps1 -FrameworkDependent              # small exe; needs the .NET 9 Desktop Runtime
./publish.ps1 -Zip                             # also zips the result
./publish.ps1 -InstallTo D:\Tools\BuildLedger  # build and drop the exe into your portable folder
```

The output goes to `artifacts\`. Copy `BuildLedger.exe` to any writable folder and run it: `Data\`, `Vault\` and `Backups\` appear next to it. `-InstallTo` works even while Build Ledger is open there; restart it to switch to the new build.

## Updating

- **In the app.** Build Ledger looks for a new release once a day (you can switch this off). When one is out, it shows up at the bottom of the sidebar and in **Settings → About & updates** with its release notes. **Install and restart** then:
  1. downloads the new `BuildLedger.exe` and checks it against the release's SHA-256 checksums;
  2. backs up your database;
  3. swaps the exe and starts the new version.

  If anything fails along the way, nothing is changed. You can also run `BuildLedger.exe --update` to update right away.
- **By hand.** Download `BuildLedger.exe` from [Releases](https://github.com/mugen89/Build-Ledger/releases) and replace the old one. Keep `Data\`, `Vault\` and `Backups\` next to it.
- **From source.** Builds you run with `dotnet run` don't replace themselves; pull and rebuild instead, or use `./publish.ps1 -InstallTo <your folder>`.
- **Your data carries over.** When a new version changes the database format, it upgrades `ledger.db` on first start and keeps a copy of the old file in `Backups\` (`premigration_v1_….db`). An older exe refuses to open data saved by a newer one instead of damaging it. New settings get their defaults, and the vault is plain folders, so nothing else needs converting.

## Keyboard shortcuts

| Keys | Action |
|---|---|
| Ctrl+K | Search & commands |
| Ctrl+N | New entry |
| Ctrl+Shift+N | Quick note to Inbox |
| Ctrl+Shift+P | New project |
| Ctrl+V | Paste images / files into the current entry |
| `[[` | Link to another entry while typing |
| Ctrl+Click | Open a `[[link]]` in an editor |
| Alt+← / Alt+→ | Back / forward |
| Ctrl+1…9 | Jump to project 1…9 |
| Ctrl+\\ | Toggle the sidebar |
| Ctrl+Shift+S | Show or hide the Scrambles |
| Ctrl+Z | Bring back the last thing deleted |
| Ctrl+, | Settings |
| Ctrl+A Del F2 Enter P Esc | Gallery: select all, delete, rename, open, pull out, clear the selection |
| ← → E I Del F2 P | Lightbox: browse, edit, info, discard, rename, pull out |
| ← → F G T B S Ctrl+W | Reference window: browse, flip, grey, on top, strip, sheet, close |
| Ctrl+Z / Ctrl+S / Enter | Image editor: undo, save copy, apply crop |
| Space ← → Home C R | Animatic: play / pause, step, restart, captions, loop |
| Esc | Close dialogs and overlays |

## Custom themes

Settings → Appearance → **Export current theme as JSON** writes a file to `Data\Themes\`. Copy it, change the `id`, `name` and colors (`bg`, `sidebar`, `surface`, `raised`, `border`, `text`, `textMuted`, `textFaint`, `accent`, `accentText`, plus optional `danger`, `warning`, `success`, `link`, `fontFamily`), then click **Reload custom themes**.

## Project layout

```
src/BuildLedger.Core     storage engine: SQLite schema and migrations, vault folders, links, tags, stamps,
                         discards, backups, update client (no UI)
src/BuildLedger.App      WPF app (MVVM with CommunityToolkit.Mvvm): views, themes, image tools, updater
tests/BuildLedger.Core.Tests   xUnit tests for the engine
publish.ps1              portable publishing (and the release files)
release.ps1              cuts a new version: version bump, changelog, tests, commit, tag, push
build/release-notes.ps1  turns a CHANGELOG.md section into release notes
.github/workflows/       CI (build + tests) and the release pipeline
CHANGELOG.md             what changed in each version
```

### Releasing a new version

1. Write what changed under `## [Unreleased]` in `CHANGELOG.md`.
2. Run `./release.ps1 0.2.0 -Push`. It sets `<Version>` in `Directory.Build.props`, dates the changelog section, runs the tests, commits, tags `v0.2.0` and pushes. Without `-Push` it stops after tagging locally.
3. The [Release workflow](.github/workflows/release.yml) builds `BuildLedger.exe`, `BuildLedger-fd.exe` and `SHA256SUMS.txt` and publishes them as a GitHub release, with the changelog section as the notes. Every copy of Build Ledger offers the update from then on.

### Changing the database

Schema changes are migrations. Add a step to `Database.Migrations` in [`Database.cs`](src/BuildLedger.Core/Data/Database.cs) with the next number:

```csharp
new(2, "Entries get a mood", "ALTER TABLE entries ADD COLUMN mood TEXT NOT NULL DEFAULT '';"),
```

- Never edit, renumber or remove a step that has been released.
- Each step runs in one transaction with its version bump. Foreign keys are checked before it commits.
- The database is backed up before the first step runs.
- A step can also run C# (`Code: (connection, transaction) => …`) for changes SQL can't express.

### Testing the updater locally

`BL_UPDATE_API` points the updater at any server with GitHub's layout (`/repos/mugen89/Build-Ledger/releases/latest`). To test, publish two versions (`./publish.ps1 -Version 0.1.1 -Output …`), serve a `latest` JSON and the newer exe with `python -m http.server`, then start the older exe with `BL_UPDATE_API=http://127.0.0.1:8765` and `--update`.

### Developer screenshot mode

The app can render any page to a PNG without showing a window. This is useful for checking layouts:

```powershell
BuildLedger.exe --root D:\tmp\bl --demo --page entry:@character:gallery --screenshot out.png [--theme paper] [--size 1440x900] [--overlay palette|newentry|lightbox|editor|confirm|toast|scrambles|rename|flow|storycard|ideas|tray-files|panel|animatic|notes-edit]
```

WPF binding errors for that page are written to `out.png.bindings.txt`, and controls in the title-bar band that a click would not reach (Windows takes it for a drag of the window) to `out.png.caption.txt`. Both files are empty when all is well.

## Ideas for later

- A timeline view of story cards by in-world date
- Relationship map across projects
- Export a character sheet as PDF
- Optional sync helpers for cloud folders
