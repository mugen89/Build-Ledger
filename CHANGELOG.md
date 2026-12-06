# Changelog

What changed in each version of Build Ledger, newest first. When a version is released, its section becomes the release notes on GitHub and in the app's update panel.

## [Unreleased]

## [0.5.0] - 2026-12-06

### Added

- **Prompt snippets in the Scrambles**: a second pile for the bits of prompts you reuse (styles, lighting, quality tags, negatives…). Switch the drawer between *Scraps* and *Prompts* at its top.
  - Write one in the box at the top (Enter), with the pencil for a longer one with a name, or paste or drop text and `.txt` / `.md` files. Prompts from the Prompt Library can be dropped in too.
  - Click a snippet to copy it, or drag it into any text box, also in your browser or another app. *Insert* (when you point at a snippet) puts it where you were typing on the page, with commas around it as prompts are usually written.
  - Snippets show their `{{variables}}` and how often they were used. They have sections of their own, can move to Scraps and back, and *Save to the Prompt Library* turns one into a full prompt.
  - They live in the vault's `_Prompt Snippets` folder, one text file each.
- **The Scrambles as a page**: the expand button in the drawer (or a right-click on *Scrambles* in the sidebar) opens a pile at full size, to browse it by section, search, sort (your order, newest, name, most or recently used) and drag things between sections. *Back to the drawer* returns to where you were.
- **Zoom in the picture viewer**: Ctrl+mouse wheel zooms where the pointer is (a touchpad pinch too), and so do the − / + buttons in the top bar or the + and − keys. The wheel scrolls a zoomed picture (Shift+wheel sideways) and dragging moves it. A click, Z or 0 switches between the whole picture and 100%, and 1 shows it at 100%. Zoomed in far, the picture shows at its full resolution.

### Changed

- The database format moves to v4 on first start (for prompt snippets). A copy of the old file is kept in `Backups\`.

## [0.4.0] - 2026-12-05

### Added

- **Several notes per entry**: the Notes tab lists an entry's notes on the left. Click *New note*, give it a title if you like (Backstory, Voice, Design tasks…), and drag notes to reorder them. Point at a note to delete it; Undo (or Ctrl+Z) brings it back.
  - Notes you already have become the first note, unchanged.
  - Search, [[links]], backlinks, renaming, History and the Markdown file in the vault cover every note. In the vault file each titled note gets a heading, so it reads well in Obsidian too.
  - The reference *Sheet* shows all of an entry's notes.

### Fixed

- **Saving an edited image**: *Save as copy*, *Replace original*, Undo and Back in the image editor's top bar did nothing when clicked; the window took the click for its title bar and started a drag (Ctrl+S still worked). The buttons along the lightbox's top bar had the same problem. Both now respond to clicks.
- Saving in the image editor applies a crop you drew but did not apply yet, so the saved picture is what you see. Closing the editor with such a crop asks first.

## [0.3.0] - 2026-12-05

### Added

- **Sections of your own** in a project, such as Scenes, Quests or Factions. Click *Add section* in the sidebar, the *+ Section* button on the project page or the card at the end of the overview:
  - Start from a ready-made section (Scenes, Quests, Factions, Creatures, Vehicles, Levels, Chapters, Lore), from a section of another project, or from scratch.
  - Pick its name, icon and color, and the parts its entries have: details (a spec sheet with fields), notes, gallery, storyboard, AI prompts and history. Choose the part an entry opens on.
  - Give it its own fields (drag to reorder, tick *Long text* for paragraphs) and gallery folders.
  - A section belongs to its project and has a folder of its own in the project folder. Right-click it in the sidebar to add an entry, edit it, reorder it or delete it. Deleting a section keeps its entries as notes, and Undo brings it back.
- **Selecting in galleries**: click a picture to select it, Ctrl+click, Shift+click or drag a box to select more, and Ctrl+A to select all. A selection drags, moves, copies, pulls out and deletes as a group. Double-click (or Enter) opens a picture.
- **Deleting in galleries**: Del, the *Delete* button on the selection bar, or the menu. Pictures go to Discards, and Undo (or Ctrl+Z) brings them back.
- **Moving pictures between tabs and folders** in a gallery: drag them onto a tab (Art, References…) or a folder, or use *Move to*. Open a folder to see what is inside it, and go back up.
- **Reference windows**: pull pictures, or a whole entry, out into a window of their own that stays on top of other apps while you draw or work elsewhere.
  - Click the corner button on a picture, press P, or drag a picture out of the app and let go anywhere (on the desktop, over another app) to open the window right there.
  - Browse with ← → or the strip of pictures (B), flip (F) or grey out (G) to check a drawing, zoom, make the window see-through, and choose whether it stays on top (T).
  - The *Sheet* (S) shows an entry's picture with its fields and notes. Pull an entry out from its header or its menu.
- **The picture on top of an entry**: click it to pick another from the gallery, use the arrows that show when you point at it, or drop a picture on it (from the gallery, the Scrambles or Explorer).
- **Renaming pictures and files**: F2 or *Rename* in galleries, the lightbox and the Scrambles. The entry's notes follow the new name, so embedded pictures keep showing.
- **Sections in the Scrambles**: group ideas and files with *New section*, then fold, rename, reorder or delete sections (what was in a deleted one stays, unsorted). Drag things between sections. Each section is a folder in `Vault\_Scrambles`.
- **Quiet deleting** (the moon next to Discards in the sidebar, or Settings): no "are you sure?" and no "Deleted" notes for things that go to Discards, for when you are cleaning up. Ctrl+Z still brings back the last thing deleted.

### Changed

- Several selected pictures dropped on a board, a storyboard or the Scrambles all arrive (on a board, in a fanned-out pile).
- Long entry titles wrap instead of being cut off.
- The database format moves to v3 on first start (for project sections). A copy of the old file is kept in `Backups\`.

## [0.2.0] - 2026-12-05

### Added

- **Story tab** in every project, for planning a narrative game:
  - **Outline**: lanes for acts, chapters or routes, holding cards for beats, scenes, choices, endings, twists, gameplay moments, questions and notes. Type into a lane to add a card (end it with `?` to make a question, or start it with `Choice:`), and drag cards between lanes.
  - **Flow**: the same cards on a canvas. Connect cards by dragging from a card's handle and label the arrows; the arrows leaving a choice are its options.
  - **Structure templates** to start from: three acts, a branching game story, Save the Cat!, the Hero's Journey, the story circle, Kishōtenketsu, a quest, a mystery.
  - **Brainstorm panel**: question decks, "what if" prompts built from your own characters, places and props, twist dice, and a brain dump that turns each line into a card.
  - **Copy for AI**: the outline plus a request (what could happen next, find plot holes, suggest player choices, design the endings…), ready to paste into any AI chat. Build Ledger itself sends nothing anywhere.
  - Any card can become a full entry.
- **Storyboards**: a new Storyboards section in every project (existing projects get it too). Storyboard and Narrative entries have a storyboard, and any other entry can start one ("Start a storyboard" in its menu):
  - Each panel has a picture, a shot size, a camera move, action, dialogue, sound, notes, timing and a transition.
  - Drop pictures to add panels, or drop one on a panel to replace its picture. The pictures are kept in the entry's `Panels` folder.
  - Panels take their frame shape from the entry's *Aspect ratio* field (16:9, 2.39:1, or one you type).
  - **Animatic**: plays the panels with their timing, captions and fades (Space, ← →, C, R, Esc).
  - **Copy shot list** copies the panels as a Markdown table.
- **Scrambles**: a scratch drawer you can open on every page (Ctrl+Shift+S), kept in `Vault\_Scrambles`. Jot ideas, drop or paste files, then drag them out onto entries, galleries, boards, storyboards or story lanes.
- **Boards**: several boards per project, each either automatic (every entry) or hand-picked. A pull-out tray lists what is not on the board yet (entries, files, story cards). Drag from the tray to place something; drop a card on the tray to take it off. Pictures, files and story cards can sit on a board too.
- **Folders** in entry galleries and project files: nest, rename and move them, and open them in Explorer.
- **Renaming finds references**: `[[links]]` already followed a rename; now a review dialog also lists plain-text mentions (such as "Kael") so you can choose which ones to change.
- Command palette: open a project's story or board, copy the story for an AI chat, play the animatic, copy the shot list.

### Changed

- On narrow windows the Scrambles drawer and side panels float over the page instead of squeezing it, tab strips tighten their spacing before they wrap, and a board's filter chips move to a row of their own.
- The database format moves to v2 on first start. A copy of the old file is kept in `Backups\`.

## [0.1.0] - 2026-12-05

The first version.

- **Projects** with ordered sections for characters, props, locations, narrative, styles, prompts and notes, plus an Inbox for loose ideas and a Files area per project.
- **Entries** with a bio maker (field templates), a gallery with collections, Markdown notes, history snapshots, status, rating, tags and pins.
- **Connections**: Obsidian-style `[[links]]` with autocomplete and backlinks, labelled connections, and a board canvas for each project.
- **Images**: a lightbox, and an editor for cropping, rotating, adjusting, filtering and resizing.
- **AI prompts**: a prompt library with `{{variables}}`, model and seed fields, and a gallery for results.
- **Tags, stamps and discards**: customizable stamps with tokens, automatic file naming, and a Discards bin so nothing is lost by accident.
- **Two portable stores** next to the exe: a SQLite database (`Data\ledger.db`) and the `Vault\` folders with Markdown copies, which also work as an Obsidian vault.
- **11 themes**, plus custom theme files, an accent color, interface scale and writing font.
- **Updates**: a daily check against GitHub releases, a one-click install that backs up the database first, and automatic database upgrades between versions.
