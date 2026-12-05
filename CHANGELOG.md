# Changelog

What changed in each version of Build Ledger, newest first. When a version is released, its section becomes the release notes on GitHub and in the app's update panel.

## [Unreleased]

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
