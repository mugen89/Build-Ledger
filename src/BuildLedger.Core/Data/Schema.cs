using Dapper;
using Microsoft.Data.Sqlite;

namespace BuildLedger.Core.Data;

internal static class Schema
{
    /// <summary>
    /// v2: the Scrambles pile, several boards per project (board_items replaces board_positions),
    /// storyboard panels and the story outline (lanes and cards).
    /// </summary>
    public const string V2 = """
        CREATE TABLE IF NOT EXISTS scraps (
            id           TEXT PRIMARY KEY,
            file_rel     TEXT NOT NULL,
            discard_rel  TEXT,
            kind         TEXT NOT NULL DEFAULT 'other',
            caption      TEXT NOT NULL DEFAULT '',
            color        TEXT NOT NULL DEFAULT '',
            width        INTEGER NOT NULL DEFAULT 0,
            height       INTEGER NOT NULL DEFAULT 0,
            size_bytes   INTEGER NOT NULL DEFAULT 0,
            sort_order   INTEGER NOT NULL DEFAULT 0,
            discarded_at INTEGER,
            created_at   INTEGER NOT NULL,
            updated_at   INTEGER NOT NULL
        );

        CREATE TABLE IF NOT EXISTS boards (
            id           TEXT PRIMARY KEY,
            project_id   TEXT NOT NULL REFERENCES projects(id) ON DELETE CASCADE,
            kind         TEXT NOT NULL DEFAULT 'board',
            title        TEXT NOT NULL,
            auto_entries INTEGER NOT NULL DEFAULT 0,
            sort_order   INTEGER NOT NULL DEFAULT 0,
            opened_at    INTEGER NOT NULL DEFAULT 0,
            created_at   INTEGER NOT NULL,
            updated_at   INTEGER NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_boards_project ON boards(project_id, kind, sort_order);

        CREATE TABLE IF NOT EXISTS board_items (
            board_id  TEXT NOT NULL REFERENCES boards(id) ON DELETE CASCADE,
            item_id   TEXT NOT NULL,
            item_type TEXT NOT NULL,
            x         REAL NOT NULL DEFAULT 0,
            y         REAL NOT NULL DEFAULT 0,
            width     REAL NOT NULL DEFAULT 0,
            hidden    INTEGER NOT NULL DEFAULT 0,
            PRIMARY KEY (board_id, item_id)
        );
        CREATE INDEX IF NOT EXISTS ix_board_items_item ON board_items(item_id);

        ALTER TABLE board_notes ADD COLUMN board_id TEXT REFERENCES boards(id) ON DELETE CASCADE;

        CREATE TABLE IF NOT EXISTS story_lanes (
            id         TEXT PRIMARY KEY,
            project_id TEXT NOT NULL REFERENCES projects(id) ON DELETE CASCADE,
            title      TEXT NOT NULL,
            color      TEXT NOT NULL DEFAULT '',
            sort_order INTEGER NOT NULL DEFAULT 0,
            created_at INTEGER NOT NULL,
            updated_at INTEGER NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_story_lanes_project ON story_lanes(project_id, sort_order);

        CREATE TABLE IF NOT EXISTS story_cards (
            id         TEXT PRIMARY KEY,
            project_id TEXT NOT NULL REFERENCES projects(id) ON DELETE CASCADE,
            lane_id    TEXT REFERENCES story_lanes(id) ON DELETE SET NULL,
            kind       TEXT NOT NULL DEFAULT 'beat',
            title      TEXT NOT NULL DEFAULT '',
            text       TEXT NOT NULL DEFAULT '',
            color      TEXT NOT NULL DEFAULT '',
            entry_id   TEXT,
            status     TEXT NOT NULL DEFAULT 'idea',
            sort_order INTEGER NOT NULL DEFAULT 0,
            created_at INTEGER NOT NULL,
            updated_at INTEGER NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_story_cards_project ON story_cards(project_id, lane_id, sort_order);

        CREATE TABLE IF NOT EXISTS story_panels (
            id          TEXT PRIMARY KEY,
            entry_id    TEXT NOT NULL REFERENCES entries(id) ON DELETE CASCADE,
            asset_id    TEXT,
            sort_order  INTEGER NOT NULL DEFAULT 0,
            shot        TEXT NOT NULL DEFAULT '',
            camera      TEXT NOT NULL DEFAULT '',
            action      TEXT NOT NULL DEFAULT '',
            dialogue    TEXT NOT NULL DEFAULT '',
            sound       TEXT NOT NULL DEFAULT '',
            notes       TEXT NOT NULL DEFAULT '',
            duration_ms INTEGER NOT NULL DEFAULT 3000,
            transition  TEXT NOT NULL DEFAULT '',
            created_at  INTEGER NOT NULL,
            updated_at  INTEGER NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_story_panels_entry ON story_panels(entry_id, sort_order);
        """;

    /// <summary>v3: sections a project adds to the built-in ones (Scenes, Quests…).</summary>
    public const string V3 = """
        CREATE TABLE IF NOT EXISTS sections (
            id               TEXT PRIMARY KEY,
            project_id       TEXT NOT NULL REFERENCES projects(id) ON DELETE CASCADE,
            singular         TEXT NOT NULL,
            plural           TEXT NOT NULL,
            folder           TEXT NOT NULL,
            glyph            TEXT NOT NULL DEFAULT '',
            color            TEXT NOT NULL DEFAULT '',
            description      TEXT NOT NULL DEFAULT '',
            collections_json TEXT NOT NULL DEFAULT '[]',
            parts_json       TEXT NOT NULL DEFAULT '[]',
            fields_json      TEXT NOT NULL DEFAULT '[]',
            sort_order       INTEGER NOT NULL DEFAULT 0,
            created_at       INTEGER NOT NULL,
            updated_at       INTEGER NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_sections_project ON sections(project_id, sort_order);
        """;

    /// <summary>v4: the Scrambles get a second pile, prompt snippets, which count how often they are used.</summary>
    public const string V4 = """
        ALTER TABLE scraps ADD COLUMN pile TEXT NOT NULL DEFAULT '';
        ALTER TABLE scraps ADD COLUMN uses INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE scraps ADD COLUMN used_at INTEGER;
        CREATE INDEX IF NOT EXISTS ix_scraps_pile ON scraps(pile, discarded_at);
        """;

    /// <summary>
    /// v2 data step: every project gets a "Main board" that keeps showing all its entries, and takes over
    /// the positions and sticky notes of the single v1 board.
    /// </summary>
    public static void MoveBoardsToV2(SqliteConnection c, SqliteTransaction tx)
    {
        var now = Clock.NowMs();
        foreach (var projectId in c.Query<string>("SELECT id FROM projects", transaction: tx).ToList())
        {
            var boardId = Ids.New();
            c.Execute("""
                INSERT INTO boards (id, project_id, kind, title, auto_entries, sort_order, opened_at, created_at, updated_at)
                VALUES (@boardId, @projectId, 'board', 'Main board', 1, 0, 0, @now, @now)
                """, new { boardId, projectId, now }, tx);
            c.Execute("""
                INSERT OR IGNORE INTO board_items (board_id, item_id, item_type, x, y, width, hidden)
                SELECT @boardId, bp.item_id, 'entry', bp.x, bp.y, 0, 0 FROM board_positions bp
                WHERE bp.project_id = @projectId AND NOT EXISTS (SELECT 1 FROM board_notes n WHERE n.id = bp.item_id)
                """, new { boardId, projectId }, tx);
            c.Execute("UPDATE board_notes SET board_id = @boardId WHERE project_id = @projectId", new { boardId, projectId }, tx);
            c.Execute("""
                INSERT OR IGNORE INTO board_items (board_id, item_id, item_type, x, y, width, hidden)
                SELECT @boardId, n.id, 'note', n.x, n.y, n.width, 0 FROM board_notes n WHERE n.project_id = @projectId
                """, new { boardId, projectId }, tx);
        }
        c.Execute("DROP TABLE IF EXISTS board_positions", transaction: tx);
    }

    public const string V1 = """
        CREATE TABLE IF NOT EXISTS meta (
            key   TEXT PRIMARY KEY,
            value TEXT
        );

        CREATE TABLE IF NOT EXISTS projects (
            id             TEXT PRIMARY KEY,
            name           TEXT NOT NULL,
            description    TEXT NOT NULL DEFAULT '',
            color          TEXT NOT NULL DEFAULT '',
            icon           TEXT NOT NULL DEFAULT '',
            cover_asset_id TEXT,
            folder_rel     TEXT NOT NULL,
            discard_rel    TEXT,
            sort_order     INTEGER NOT NULL DEFAULT 0,
            is_pinned      INTEGER NOT NULL DEFAULT 0,
            discarded_at   INTEGER,
            created_at     INTEGER NOT NULL,
            updated_at     INTEGER NOT NULL
        );

        CREATE TABLE IF NOT EXISTS entries (
            id             TEXT PRIMARY KEY,
            project_id     TEXT REFERENCES projects(id) ON DELETE CASCADE,
            parent_id      TEXT,
            kind           TEXT NOT NULL,
            title          TEXT NOT NULL,
            title_key      TEXT NOT NULL DEFAULT '',
            summary        TEXT NOT NULL DEFAULT '',
            body           TEXT NOT NULL DEFAULT '',
            status         TEXT NOT NULL DEFAULT 'idea',
            rating         INTEGER NOT NULL DEFAULT 0,
            color          TEXT NOT NULL DEFAULT '',
            cover_asset_id TEXT,
            props_json     TEXT NOT NULL DEFAULT '{}',
            folder_rel     TEXT NOT NULL,
            discard_rel    TEXT,
            sort_order     INTEGER NOT NULL DEFAULT 0,
            is_pinned      INTEGER NOT NULL DEFAULT 0,
            discarded_at   INTEGER,
            created_at     INTEGER NOT NULL,
            updated_at     INTEGER NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_entries_project ON entries(project_id, kind, sort_order);
        CREATE INDEX IF NOT EXISTS ix_entries_parent  ON entries(parent_id);
        CREATE INDEX IF NOT EXISTS ix_entries_title   ON entries(title_key);
        CREATE INDEX IF NOT EXISTS ix_entries_updated ON entries(updated_at);

        CREATE TABLE IF NOT EXISTS entry_fields (
            id           TEXT PRIMARY KEY,
            entry_id     TEXT NOT NULL REFERENCES entries(id) ON DELETE CASCADE,
            label        TEXT NOT NULL,
            value        TEXT NOT NULL DEFAULT '',
            is_multiline INTEGER NOT NULL DEFAULT 0,
            sort_order   INTEGER NOT NULL DEFAULT 0
        );
        CREATE INDEX IF NOT EXISTS ix_fields_entry ON entry_fields(entry_id, sort_order);

        CREATE TABLE IF NOT EXISTS assets (
            id              TEXT PRIMARY KEY,
            entry_id        TEXT REFERENCES entries(id) ON DELETE CASCADE,
            project_id      TEXT REFERENCES projects(id) ON DELETE CASCADE,
            file_rel        TEXT NOT NULL,
            discard_rel     TEXT,
            original_name   TEXT NOT NULL DEFAULT '',
            kind            TEXT NOT NULL DEFAULT 'other',
            collection      TEXT NOT NULL DEFAULT '',
            caption         TEXT NOT NULL DEFAULT '',
            notes           TEXT NOT NULL DEFAULT '',
            width           INTEGER NOT NULL DEFAULT 0,
            height          INTEGER NOT NULL DEFAULT 0,
            size_bytes      INTEGER NOT NULL DEFAULT 0,
            parent_asset_id TEXT,
            sort_order      INTEGER NOT NULL DEFAULT 0,
            discarded_at    INTEGER,
            created_at      INTEGER NOT NULL,
            updated_at      INTEGER NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_assets_entry   ON assets(entry_id, sort_order);
        CREATE INDEX IF NOT EXISTS ix_assets_project ON assets(project_id, sort_order);
        CREATE INDEX IF NOT EXISTS ix_assets_created ON assets(created_at);

        CREATE TABLE IF NOT EXISTS tags (
            id         TEXT PRIMARY KEY,
            name       TEXT NOT NULL,
            name_key   TEXT NOT NULL UNIQUE,
            color      TEXT NOT NULL DEFAULT '',
            created_at INTEGER NOT NULL
        );

        CREATE TABLE IF NOT EXISTS item_tags (
            tag_id     TEXT NOT NULL REFERENCES tags(id) ON DELETE CASCADE,
            item_id    TEXT NOT NULL,
            item_type  TEXT NOT NULL,
            created_at INTEGER NOT NULL,
            PRIMARY KEY (tag_id, item_id)
        );
        CREATE INDEX IF NOT EXISTS ix_item_tags_item ON item_tags(item_id);

        CREATE TABLE IF NOT EXISTS stamp_templates (
            id         TEXT PRIMARY KEY,
            name       TEXT NOT NULL,
            template   TEXT NOT NULL,
            color      TEXT NOT NULL DEFAULT '',
            icon       TEXT NOT NULL DEFAULT '',
            sort_order INTEGER NOT NULL DEFAULT 0
        );

        CREATE TABLE IF NOT EXISTS stamps (
            id          TEXT PRIMARY KEY,
            template_id TEXT,
            item_id     TEXT NOT NULL,
            item_type   TEXT NOT NULL,
            text        TEXT NOT NULL,
            color       TEXT NOT NULL DEFAULT '',
            icon        TEXT NOT NULL DEFAULT '',
            created_at  INTEGER NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_stamps_item ON stamps(item_id, created_at);

        CREATE TABLE IF NOT EXISTS links (
            source_id   TEXT NOT NULL REFERENCES entries(id) ON DELETE CASCADE,
            target_key  TEXT NOT NULL,
            target_text TEXT NOT NULL,
            PRIMARY KEY (source_id, target_key)
        );
        CREATE INDEX IF NOT EXISTS ix_links_target ON links(target_key);

        CREATE TABLE IF NOT EXISTS connections (
            id         TEXT PRIMARY KEY,
            from_id    TEXT NOT NULL,
            to_id      TEXT NOT NULL,
            label      TEXT NOT NULL DEFAULT '',
            created_at INTEGER NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_connections_from ON connections(from_id);
        CREATE INDEX IF NOT EXISTS ix_connections_to   ON connections(to_id);

        CREATE TABLE IF NOT EXISTS revisions (
            id          TEXT PRIMARY KEY,
            entry_id    TEXT NOT NULL REFERENCES entries(id) ON DELETE CASCADE,
            title       TEXT NOT NULL,
            summary     TEXT NOT NULL DEFAULT '',
            body        TEXT NOT NULL DEFAULT '',
            fields_json TEXT NOT NULL DEFAULT '[]',
            props_json  TEXT NOT NULL DEFAULT '{}',
            note        TEXT NOT NULL DEFAULT '',
            created_at  INTEGER NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_revisions_entry ON revisions(entry_id, created_at);

        CREATE TABLE IF NOT EXISTS board_positions (
            project_id TEXT NOT NULL,
            item_id    TEXT NOT NULL,
            x          REAL NOT NULL,
            y          REAL NOT NULL,
            PRIMARY KEY (project_id, item_id)
        );

        CREATE TABLE IF NOT EXISTS board_notes (
            id         TEXT PRIMARY KEY,
            project_id TEXT NOT NULL REFERENCES projects(id) ON DELETE CASCADE,
            text       TEXT NOT NULL DEFAULT '',
            color      TEXT NOT NULL DEFAULT '',
            x          REAL NOT NULL,
            y          REAL NOT NULL,
            width      REAL NOT NULL DEFAULT 220,
            created_at INTEGER NOT NULL,
            updated_at INTEGER NOT NULL
        );

        CREATE TABLE IF NOT EXISTS field_templates (
            id          TEXT PRIMARY KEY,
            kind        TEXT NOT NULL,
            name        TEXT NOT NULL,
            fields_json TEXT NOT NULL,
            sort_order  INTEGER NOT NULL DEFAULT 0
        );
        """;
}
