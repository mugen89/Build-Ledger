using BuildLedger.Core.Models;
using Dapper;
using Microsoft.Data.Sqlite;

namespace BuildLedger.Core;

/// <summary>
/// Boards: free canvases inside a project. A project can have several; each keeps its own placements
/// (board_items) and sticky notes. "Automatic" boards show every entry (story boards: every story card)
/// without pulling them on; items put back into the tray stay hidden there.
/// </summary>
public sealed partial class Ledger
{
    const string BoardInsert = """
        INSERT INTO boards (id, project_id, kind, title, auto_entries, sort_order, opened_at, created_at, updated_at)
        VALUES (@Id, @ProjectId, @Kind, @Title, @AutoEntries, @SortOrder, @OpenedAt, @CreatedAt, @UpdatedAt)
        """;

    const string PlacementUpsert = """
        INSERT INTO board_items (board_id, item_id, item_type, x, y, width, hidden)
        VALUES (@BoardId, @ItemId, @ItemType, @X, @Y, @Width, 0)
        ON CONFLICT(board_id, item_id) DO UPDATE SET
            item_type = excluded.item_type, x = excluded.x, y = excluded.y,
            width = CASE WHEN excluded.width > 0 THEN excluded.width ELSE board_items.width END,
            hidden = 0
        """;

    // ------------------------------------------------------------------ boards

    /// <summary>The project's boards of a kind, in order. A first board is created when there is none.</summary>
    public IReadOnlyList<Board> GetBoards(string projectId, string kind = BoardKinds.Board)
    {
        using var c = Open();
        var list = c.Query<Board>("SELECT * FROM boards WHERE project_id=@projectId AND kind=@kind ORDER BY sort_order, created_at",
            new { projectId, kind }).ToList();
        if (list.Count > 0 || GetProject(projectId) == null) return list;
        var title = kind == BoardKinds.Story ? "Story flow" : "Main board";
        return [InsertBoard(c, projectId, kind, title, autoEntries: true)];
    }

    public Board? GetBoard(string? id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        using var c = Open();
        return c.QuerySingleOrDefault<Board>("SELECT * FROM boards WHERE id=@id", new { id });
    }

    /// <summary>The board to show when the project's board tab opens: the one used last.</summary>
    public Board GetCurrentBoard(string projectId) =>
        GetBoards(projectId).OrderByDescending(b => b.OpenedAt).ThenBy(b => b.SortOrder).First();

    /// <summary>The project's story flow (created on first use).</summary>
    public Board GetStoryBoard(string projectId) => GetBoards(projectId, BoardKinds.Story)[0];

    public void MarkBoardOpened(string boardId)
    {
        using var c = Open();
        c.Execute("UPDATE boards SET opened_at=@now WHERE id=@boardId", new { boardId, now = Now() });
    }

    public Board CreateBoard(string projectId, string title, bool autoEntries = false)
    {
        if (GetProject(projectId) == null) throw new InvalidOperationException("Project not found.");
        Board b;
        using (var c = Open()) b = InsertBoard(c, projectId, BoardKinds.Board, title, autoEntries);
        Raise(ChangeKind.Board, b.Id, projectId);
        return b;
    }

    Board InsertBoard(SqliteConnection c, string projectId, string kind, string title, bool autoEntries)
    {
        var now = Now();
        var b = new Board
        {
            ProjectId = projectId,
            Kind = kind,
            Title = string.IsNullOrWhiteSpace(title) ? "Board" : title.Trim(),
            AutoEntries = autoEntries,
            OpenedAt = now,
            CreatedAt = now,
            UpdatedAt = now,
        };
        b.SortOrder = (int)c.ExecuteScalar<long>("SELECT COALESCE(MAX(sort_order), -1) + 1 FROM boards WHERE project_id=@projectId AND kind=@kind",
            new { projectId, kind });
        c.Execute(BoardInsert, b);
        return b;
    }

    /// <summary>Saves the title and the automatic flag.</summary>
    public void SaveBoard(Board b)
    {
        b.Title = string.IsNullOrWhiteSpace(b.Title) ? "Board" : b.Title.Trim();
        b.UpdatedAt = Now();
        using (var c = Open())
            c.Execute("UPDATE boards SET title=@Title, auto_entries=@AutoEntries, updated_at=@UpdatedAt WHERE id=@Id", b);
        Raise(ChangeKind.Board, b.Id, b.ProjectId);
    }

    /// <summary>Copies a board with its placements and sticky notes.</summary>
    public Board DuplicateBoard(string boardId)
    {
        var src = GetBoard(boardId) ?? throw new InvalidOperationException("Board not found.");
        Board copy;
        using (var c = Open())
        using (var tx = c.BeginTransaction())
        {
            var now = Now();
            copy = src.Clone();
            copy.Id = Ids.New();
            copy.Title = src.Title + " (copy)";
            copy.CreatedAt = copy.UpdatedAt = copy.OpenedAt = now;
            copy.SortOrder = (int)c.ExecuteScalar<long>("SELECT COALESCE(MAX(sort_order), -1) + 1 FROM boards WHERE project_id=@ProjectId AND kind=@Kind", src, tx);
            c.Execute(BoardInsert, copy, tx);

            var notes = c.Query<BoardNote>("SELECT * FROM board_notes WHERE board_id=@boardId", new { boardId }, tx).ToDictionary(n => n.Id);
            var noteIds = new Dictionary<string, string>();
            foreach (var n in notes.Values)
            {
                var nn = new BoardNote
                {
                    ProjectId = n.ProjectId, BoardId = copy.Id, Text = n.Text, Color = n.Color, X = n.X, Y = n.Y, Width = n.Width,
                    CreatedAt = now, UpdatedAt = now,
                };
                noteIds[n.Id] = nn.Id;
                InsertNote(c, tx, nn);
            }
            foreach (var p in c.Query<BoardPlacement>("SELECT * FROM board_items WHERE board_id=@boardId", new { boardId }, tx).ToList())
            {
                p.BoardId = copy.Id;
                if (p.ItemType == ItemTypes.BoardNote)
                {
                    if (!noteIds.TryGetValue(p.ItemId, out var newId)) continue;
                    p.ItemId = newId;
                }
                c.Execute("""
                    INSERT INTO board_items (board_id, item_id, item_type, x, y, width, hidden)
                    VALUES (@BoardId, @ItemId, @ItemType, @X, @Y, @Width, @Hidden)
                    """, p, tx);
            }
            // Connections that touch a copied note are copied too.
            foreach (var conn in c.Query<Connection>("SELECT * FROM connections WHERE from_id IN @ids OR to_id IN @ids", new { ids = noteIds.Keys.ToList() }, tx).ToList())
            {
                var from = noteIds.GetValueOrDefault(conn.FromId, conn.FromId);
                var to = noteIds.GetValueOrDefault(conn.ToId, conn.ToId);
                c.Execute("INSERT INTO connections (id, from_id, to_id, label, created_at) VALUES (@id, @from, @to, @Label, @now)",
                    new { id = Ids.New(), from, to, conn.Label, now }, tx);
            }
            tx.Commit();
        }
        Raise(ChangeKind.Board, copy.Id, copy.ProjectId);
        return copy;
    }

    /// <summary>Deletes a board with its sticky notes. Entries, files and cards on it are not touched.</summary>
    public void DeleteBoard(string boardId)
    {
        var b = GetBoard(boardId);
        if (b == null) return;
        using (var c = Open())
        using (var tx = c.BeginTransaction())
        {
            var notes = c.Query<string>("SELECT id FROM board_notes WHERE board_id=@boardId", new { boardId }, tx).ToList();
            if (notes.Count > 0)
            {
                c.Execute("DELETE FROM connections WHERE from_id IN @notes OR to_id IN @notes", new { notes }, tx);
                c.Execute("DELETE FROM board_notes WHERE board_id=@boardId", new { boardId }, tx);
            }
            c.Execute("DELETE FROM board_items WHERE board_id=@boardId", new { boardId }, tx);
            c.Execute("DELETE FROM boards WHERE id=@boardId", new { boardId }, tx);
            tx.Commit();
        }
        Raise(ChangeKind.Board, boardId, b.ProjectId);
    }

    public void ReorderBoards(IReadOnlyList<string> orderedIds)
    {
        using (var c = Open())
        using (var tx = c.BeginTransaction())
        {
            for (int i = 0; i < orderedIds.Count; i++)
                c.Execute("UPDATE boards SET sort_order=@i WHERE id=@id", new { i, id = orderedIds[i] }, tx);
            tx.Commit();
        }
        Raise(ChangeKind.Board);
    }

    // ------------------------------------------------------------------ placements

    public IReadOnlyList<BoardPlacement> GetPlacements(string boardId)
    {
        using var c = Open();
        return c.Query<BoardPlacement>("SELECT * FROM board_items WHERE board_id=@boardId", new { boardId }).ToList();
    }

    /// <summary>Puts an item on a board (or moves it there, taking it out of the tray).</summary>
    public void PlaceOnBoard(string boardId, string itemId, string itemType, double x, double y, double width = 0)
    {
        var p = new BoardPlacement { BoardId = boardId, ItemId = itemId, ItemType = itemType, X = x, Y = y, Width = width };
        using (var c = Open()) c.Execute(PlacementUpsert, p);
        Raise(ChangeKind.Board, itemId);
    }

    /// <summary>Stores positions and sizes after the board was edited (no change event: the board itself made the change).</summary>
    public void SavePlacements(string boardId, IEnumerable<BoardPlacement> placements)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        foreach (var p in placements)
        {
            p.BoardId = boardId;
            c.Execute(PlacementUpsert, p, tx);
        }
        tx.Commit();
    }

    /// <summary>
    /// Takes an item off a board. On an automatic board an entry (story board: a card) is kept as a hidden
    /// placement so it does not come back by itself.
    /// </summary>
    public void RemoveFromBoard(string boardId, string itemId, string itemType)
    {
        var b = GetBoard(boardId);
        if (b == null) return;
        bool keepHidden = b.AutoEntries && itemType == (b.IsStory ? ItemTypes.Card : ItemTypes.Entry);
        using (var c = Open())
        {
            if (keepHidden)
                c.Execute("""
                    INSERT INTO board_items (board_id, item_id, item_type, x, y, width, hidden) VALUES (@boardId, @itemId, @itemType, 0, 0, 0, 1)
                    ON CONFLICT(board_id, item_id) DO UPDATE SET hidden = 1
                    """, new { boardId, itemId, itemType });
            else
                c.Execute("DELETE FROM board_items WHERE board_id=@boardId AND item_id=@itemId", new { boardId, itemId });
        }
        Raise(ChangeKind.Board, itemId, b.ProjectId);
    }

    /// <summary>Boards of the project (any kind) an item currently sits on.</summary>
    public IReadOnlyList<Board> BoardsShowing(string itemId)
    {
        using var c = Open();
        return c.Query<Board>("""
            SELECT b.* FROM boards b JOIN board_items i ON i.board_id = b.id
            WHERE i.item_id=@itemId AND i.hidden=0 ORDER BY b.kind, b.sort_order
            """, new { itemId }).ToList();
    }

    // ------------------------------------------------------------------ sticky notes

    public IReadOnlyList<BoardNote> GetBoardNotes(string boardId)
    {
        using var c = Open();
        return c.Query<BoardNote>("SELECT * FROM board_notes WHERE board_id=@boardId ORDER BY created_at", new { boardId }).ToList();
    }

    public BoardNote? GetBoardNote(string id)
    {
        using var c = Open();
        return c.QuerySingleOrDefault<BoardNote>("SELECT * FROM board_notes WHERE id=@id", new { id });
    }

    public BoardNote CreateBoardNote(Board board, double x, double y, string text = "", string color = "", double width = 220)
    {
        var now = Now();
        var n = new BoardNote
        {
            ProjectId = board.ProjectId, BoardId = board.Id, X = x, Y = y, Width = width, Text = text, Color = color,
            CreatedAt = now, UpdatedAt = now,
        };
        using (var c = Open())
        using (var tx = c.BeginTransaction())
        {
            InsertNote(c, tx, n);
            c.Execute(PlacementUpsert, new BoardPlacement { BoardId = board.Id, ItemId = n.Id, ItemType = ItemTypes.BoardNote, X = x, Y = y, Width = width }, tx);
            tx.Commit();
        }
        Raise(ChangeKind.Board, n.Id, board.ProjectId);
        return n;
    }

    static void InsertNote(SqliteConnection c, SqliteTransaction? tx, BoardNote n) =>
        c.Execute("""
            INSERT INTO board_notes (id, project_id, board_id, text, color, x, y, width, created_at, updated_at)
            VALUES (@Id, @ProjectId, @BoardId, @Text, @Color, @X, @Y, @Width, @CreatedAt, @UpdatedAt)
            """, n, tx);

    public void UpdateBoardNote(BoardNote n)
    {
        n.UpdatedAt = Now();
        using var c = Open();
        c.Execute("UPDATE board_notes SET text=@Text, color=@Color, x=@X, y=@Y, width=@Width, updated_at=@UpdatedAt WHERE id=@Id", n);
    }

    public void DeleteBoardNote(string id)
    {
        using (var c = Open())
        using (var tx = c.BeginTransaction())
        {
            c.Execute("DELETE FROM connections WHERE from_id=@id OR to_id=@id", new { id }, tx);
            c.Execute("DELETE FROM board_items WHERE item_id=@id", new { id }, tx);
            c.Execute("DELETE FROM board_notes WHERE id=@id", new { id }, tx);
            tx.Commit();
        }
        Raise(ChangeKind.Board, id);
    }

    /// <summary>Forgets every placement and connection of an item that is deleted for good.</summary>
    static void ForgetBoardItem(SqliteConnection c, SqliteTransaction tx, string itemId)
    {
        c.Execute("DELETE FROM board_items WHERE item_id=@itemId", new { itemId }, tx);
        c.Execute("DELETE FROM connections WHERE from_id=@itemId OR to_id=@itemId", new { itemId }, tx);
    }
}
