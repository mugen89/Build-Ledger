namespace BuildLedger.Core.Data;

internal static class Schema
{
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
