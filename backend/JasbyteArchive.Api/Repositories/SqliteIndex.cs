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
