using System.Text.Json;
using JasbyteArchive.Api.Domain;
using JasbyteArchive.Api.Services;
using Microsoft.Data.Sqlite;
using static JasbyteArchive.Api.ArchiveSettings;

namespace JasbyteArchive.Api.Repositories;

internal sealed class SqliteIndex(ArchiveSettings settings)
{
    private string Database => Path.Join(settings.Index, "archive.sqlite3");
    private string Marker => Path.Join(settings.Index, "dirty");
    public bool Dirty => Exists(Marker);
    public bool Present
    {
        get
        {
            foreach (var suffix in new[] { "-wal", "-shm", "-journal" }) Exists(Database + suffix);
            return Exists(Database) && new FileInfo(Database).Length > 0;
        }
    }

    // The index may disqualify a source. Never use its cached body to authorize or answer an export.
    internal IEnumerable<Entry> Exportable(Inventory inventory)
    {
        if (Dirty || !LinksReady()) throw ArchiveError.Dirty();
        using var db = Open(readOnly: true);
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            SELECT d.id,d.filename,d.revision FROM documents d
            WHERE d.ai_policy='allow_external' AND d.status IN ('inbox','draft','reviewed')
            AND EXISTS (SELECT 1 FROM index_state i WHERE i.doc_id=d.id AND i.state='ready'
                AND i.indexed_revision=d.revision AND i.filename=d.filename)
            """;
        using var rows = cmd.ExecuteReader();
        while (rows.Read())
            if (inventory.Entries.TryGetValue(rows.GetGuid(0), out var entry) && !entry.InTrash &&
                entry.Note.Fields is { AiPolicy: "allow_external", Status: "inbox" or "draft" or "reviewed" } &&
                entry.Filename == rows.GetString(1) && entry.Revision == rows.GetString(2))
                yield return entry;
    }

    public void MarkDirty()
    {
        if (!Dirty) CreateFile(Marker, [1]);
    }

    public void MarkReady()
    {
        if (Dirty) File.Delete(Marker);
    }

    private SqliteConnection Open(bool create = false, bool readOnly = false)
    {
        foreach (var suffix in new[] { "", "-wal", "-shm", "-journal" })
            Exists(Database + suffix);

        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Database,
            Mode = readOnly ? SqliteOpenMode.ReadOnly : create ? SqliteOpenMode.ReadWriteCreate : SqliteOpenMode.ReadWrite,
            Pooling = false,
            DefaultTimeout = 2
        }.ToString());
        try
        {
            connection.Open();
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    private static void Execute(SqliteTransaction transaction, string sql, params object?[] parameters)
    {
        using var cmd = transaction.Connection!.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = sql;
        for (var i = 0; i < parameters.Length; i++)
            cmd.Parameters.AddWithValue("$" + i, parameters[i] ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    // null means an already migrated archive has lost its independent baseline.
    public Guid[]? LegacyIds()
    {
        if (!Exists(settings.Index, directory: true) || !Present) return [];
        using var db = Open(readOnly: true);
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT 1 FROM sqlite_master WHERE type='table' AND name='integrity_initialized'";
        if (cmd.ExecuteScalar() != null) return null;
        cmd.CommandText = "SELECT id FROM documents UNION SELECT doc_id FROM index_state WHERE reason_code='MISSING'";
        using var reader = cmd.ExecuteReader();
        var ids = new List<Guid>();
        while (reader.Read()) ids.Add(reader.GetGuid(0));
        return ids.ToArray();
    }

    public bool LinksReady()
    {
        if (!Present) return false;
        using var db = Open(readOnly: true);
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT 1 FROM sqlite_master WHERE type='table' AND name='link_index_state'";
        if (cmd.ExecuteScalar() == null) return false;
        cmd.CommandText = "SELECT MAX(version) FROM link_index_state";
        var version = cmd.ExecuteScalar();
        if (version is null or DBNull) return false;
        if (Convert.ToInt64(version) != 1)
            throw new ArchiveError(503, "LINK_INDEX_VERSION", "연결 색인을 만든 버전에서 열어 주세요.");
        cmd.CommandText = "SELECT 1 FROM sqlite_master WHERE type='table' AND name='document_mentions'";
        return cmd.ExecuteScalar() != null;
    }

    // An externally changed source may now contain a new reference, even if it was never a candidate.
    public HashSet<Guid> Sources(Guid target, Inventory inventory)
    {
        using var db = Open(readOnly: true);
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT id,filename,revision FROM documents";
        var remaining = inventory.Entries.Values.Count(e => !e.InTrash);
        using (var rows = cmd.ExecuteReader())
        {
            while (rows.Read())
            {
                if (!inventory.Entries.TryGetValue(rows.GetGuid(0), out var entry) || entry.InTrash ||
                    entry.Filename != rows.GetString(1) || entry.Revision != rows.GetString(2))
                    throw ArchiveError.Dirty();
                remaining--;
            }
        }
        if (remaining != 0) throw ArchiveError.Dirty();

        cmd.CommandText = """
            SELECT source_id FROM document_links WHERE target_id=$id
            UNION
            SELECT source_id FROM document_mentions WHERE target_id=$id
            """;
        cmd.Parameters.AddWithValue("$id", target.ToString());
        using var reader = cmd.ExecuteReader();
        var ids = new HashSet<Guid>();
        while (reader.Read()) ids.Add(reader.GetGuid(0));
        return ids;
    }

    public void Rebuild(Inventory inventory, MissingImage[] images)
    {
        using var db = Open(create: true);
        using var transaction = db.BeginTransaction();
        Execute(transaction, """
            CREATE TABLE IF NOT EXISTS documents (
                id TEXT PRIMARY KEY, filename TEXT NOT NULL, title TEXT NOT NULL, category TEXT NOT NULL,
                type TEXT NOT NULL, status TEXT NOT NULL, ai_policy TEXT NOT NULL, revision TEXT NOT NULL,
                created_at TEXT NOT NULL, updated_at TEXT NOT NULL, body TEXT NOT NULL, search_text TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS document_tags (
                doc_id TEXT, tag TEXT, ordinal INTEGER, PRIMARY KEY(doc_id,tag));
            CREATE TABLE IF NOT EXISTS document_links (
                source_id TEXT, target_id TEXT, ordinal INTEGER, PRIMARY KEY(source_id,target_id));
            CREATE INDEX IF NOT EXISTS manual_target ON document_links(target_id,source_id);
            CREATE TABLE IF NOT EXISTS document_mentions (
                source_id TEXT NOT NULL, ordinal INTEGER NOT NULL, target_id TEXT NOT NULL,
                source_revision TEXT NOT NULL, PRIMARY KEY(source_id,ordinal));
            CREATE INDEX IF NOT EXISTS mention_target ON document_mentions(target_id,source_id);
            CREATE TABLE IF NOT EXISTS link_index_state (version INTEGER NOT NULL);
            DELETE FROM document_mentions;
            DELETE FROM link_index_state;
            CREATE TABLE IF NOT EXISTS index_state (
                doc_id TEXT, filename TEXT, state TEXT, reason_code TEXT, indexed_revision TEXT, indexed_at TEXT);
            """);
        Execute(transaction, "CREATE TABLE IF NOT EXISTS integrity_initialized (version INTEGER)");
        Execute(transaction, "CREATE TABLE IF NOT EXISTS image_check (result TEXT NOT NULL); DELETE FROM image_check;");
        Execute(transaction, "INSERT INTO image_check VALUES ($0)", JsonSerializer.Serialize(images));
        Execute(transaction, "DELETE FROM documents; DELETE FROM document_tags; DELETE FROM document_links; DELETE FROM index_state;");
        foreach (var item in inventory.Entries.Values.Where(e => !e.InTrash))
            Insert(transaction, item);
        foreach (var issue in inventory.Issues)
            Execute(transaction, """
                INSERT INTO index_state VALUES ($0, $1, 'error', $2, NULL, CURRENT_TIMESTAMP)
                """, issue.Id?.ToString(), issue.Filename, issue.Code);
        Execute(transaction, "INSERT INTO link_index_state VALUES (1)");
        transaction.Commit();
    }

    public void Update(Entry entry)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction();
        Execute(transaction, """
            DELETE FROM documents WHERE id=$0;
            DELETE FROM document_tags WHERE doc_id=$0;
            DELETE FROM document_links WHERE source_id=$0;
            DELETE FROM document_mentions WHERE source_id=$0;
            DELETE FROM index_state WHERE doc_id=$0;
            """, entry.Note.Id.ToString());
        if (!entry.InTrash) Insert(transaction, entry);
        transaction.Commit();
    }

    private static void Insert(SqliteTransaction transaction, Entry entry)
    {
        var note = entry.Note;
        var id = note.Id.ToString();
        var f = note.Fields;
        Execute(transaction, """
            INSERT INTO documents VALUES ($0,$1,$2,$3,$4,$5,$6,$7,$8,$9,$10,$11)
            """, id, entry.Filename, f.Title, f.Category, f.Type, f.Status, f.AiPolicy, entry.Revision,
            note.CreatedAt.UtcDateTime.ToString("O"), note.UpdatedAt.UtcDateTime.ToString("O"),
            f.Body, string.Join('\n', f.Title, f.Body, string.Join(' ', f.Tags)));
        for (var i = 0; i < f.Tags.Length; i++)
            Execute(transaction, "INSERT INTO document_tags VALUES ($0,$1,$2)", id, f.Tags[i], i);
        for (var i = 0; i < f.RelatedIds.Length; i++)
            Execute(transaction, "INSERT INTO document_links VALUES ($0,$1,$2)", id, f.RelatedIds[i].ToString(), i);
        var mentions = NoteLinks.Read(f.Body);
        for (var i = 0; i < mentions.Count; i++)
            Execute(transaction, "INSERT INTO document_mentions VALUES ($0,$1,$2,$3)",
                id, i, mentions[i].Target.ToString(), entry.Revision);
        Execute(transaction, """
            INSERT INTO index_state VALUES ($0,$1,'ready',NULL,$2,CURRENT_TIMESTAMP)
            """, id, entry.Filename, entry.Revision);
    }

    public string? Filename(Guid id)
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT filename FROM documents WHERE id=$id";
        cmd.Parameters.AddWithValue("$id", id.ToString());
        return cmd.ExecuteScalar() as string;
    }

    public (int Count, List<Issue> Issues, MissingImage[] Images) Status()
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM documents";
        var count = Convert.ToInt32(cmd.ExecuteScalar());
        cmd.CommandText = "SELECT result FROM image_check";
        var images = JsonSerializer.Deserialize<MissingImage[]>((string)cmd.ExecuteScalar()!) ?? throw ArchiveError.Storage();
        cmd.CommandText = "SELECT reason_code, doc_id, filename FROM index_state WHERE state='error'";
        using var reader = cmd.ExecuteReader();
        var issues = new List<Issue>();
        while (reader.Read())
            issues.Add(new(reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetGuid(1),
                Path.GetFileName(reader.GetString(2))));
        return (count, issues, images);
    }

    public List<Entry> List(bool includeBody = false)
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            SELECT id,filename,revision,created_at,updated_at,title,category,type,status,ai_policy,
              (SELECT json_group_array(tag ORDER BY ordinal) FROM document_tags WHERE doc_id=d.id),
              (SELECT json_group_array(target_id ORDER BY ordinal) FROM document_links WHERE source_id=d.id),
              CASE WHEN $body THEN body ELSE '' END
            FROM documents d
            """;
        cmd.Parameters.AddWithValue("$body", includeBody);
        using var reader = cmd.ExecuteReader();
        var entries = new List<Entry>();
        while (reader.Read())
        {
            var fields = new Fields(reader.GetString(5), reader.GetString(6),
                JsonSerializer.Deserialize<string[]>(reader.GetString(10))!, reader.GetString(7),
                reader.GetString(8), reader.GetString(9),
                JsonSerializer.Deserialize<Guid[]>(reader.GetString(11))!, reader.GetString(12));
            var note = new Note(reader.GetGuid(0), reader.GetDateTimeOffset(3), reader.GetDateTimeOffset(4), fields);
            entries.Add(new(note, reader.GetString(1), reader.GetString(2), false));
        }
        return entries;
    }
}
