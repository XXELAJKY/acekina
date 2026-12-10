using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace PatientFlow.Core;

/// <summary>Úložisko v SQLite (C:\ProgramData\PatientFlow\patientflow.db): nastavenia, volania, médiá, udalosti.</summary>
public sealed class Store
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private readonly string _cs;
    private readonly object _settingsLock = new();
    private AppSettings? _settingsCache;

    public Store(string dbPath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(dbPath))!);
        _cs = new SqliteConnectionStringBuilder { DataSource = dbPath, Cache = SqliteCacheMode.Shared, Pooling = true }.ToString();
        Migrate();
    }

    private SqliteConnection Open()
    {
        var c = new SqliteConnection(_cs);
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "PRAGMA busy_timeout=5000;";
        cmd.ExecuteNonQuery();
        return c;
    }

    private void Migrate()
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            PRAGMA journal_mode=WAL;
            CREATE TABLE IF NOT EXISTS settings (key TEXT PRIMARY KEY, value TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS calls (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                patient_no TEXT NOT NULL, door_id TEXT NOT NULL, door_label TEXT NOT NULL, display_id TEXT NOT NULL,
                received_at TEXT NOT NULL, show_at TEXT NOT NULL, show_until TEXT NOT NULL, expires_at TEXT,
                source TEXT NOT NULL, source_file TEXT);
            CREATE INDEX IF NOT EXISTS ix_calls_received ON calls(received_at);
            CREATE TABLE IF NOT EXISTS media (
                id TEXT PRIMARY KEY, name TEXT NOT NULL, kind TEXT NOT NULL, file_name TEXT NOT NULL,
                size_bytes INTEGER NOT NULL, version INTEGER NOT NULL, created_at TEXT NOT NULL,
                valid_from TEXT, valid_to TEXT, slide_count INTEGER NOT NULL DEFAULT 0, placeholders TEXT,
                status TEXT NOT NULL, error TEXT);
            CREATE TABLE IF NOT EXISTS events (
                id INTEGER PRIMARY KEY AUTOINCREMENT, time TEXT NOT NULL, component TEXT NOT NULL,
                level TEXT NOT NULL, message TEXT NOT NULL);
            CREATE INDEX IF NOT EXISTS ix_events_time ON events(time);
            """;
        cmd.ExecuteNonQuery();
    }

    // ---------- nastavenia ----------

    public AppSettings GetSettings()
    {
        lock (_settingsLock)
        {
            if (_settingsCache is not null) return _settingsCache;
            using var c = Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT value FROM settings WHERE key='app'";
            var json = cmd.ExecuteScalar() as string;
            _settingsCache = json is null ? new AppSettings() : JsonSerializer.Deserialize<AppSettings>(json, Json) ?? new AppSettings();
            return _settingsCache;
        }
    }

    public bool HasSettings()
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM settings WHERE key='app'";
        return Convert.ToInt64(cmd.ExecuteScalar()) > 0;
    }

    public void SaveSettings(AppSettings s)
    {
        lock (_settingsLock)
        {
            using var c = Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "INSERT INTO settings(key,value) VALUES('app',$v) ON CONFLICT(key) DO UPDATE SET value=excluded.value";
            cmd.Parameters.AddWithValue("$v", JsonSerializer.Serialize(s, Json));
            cmd.ExecuteNonQuery();
            _settingsCache = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(s, Json), Json);
        }
    }

    public string? GetValue(string key)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT value FROM settings WHERE key=$k";
        cmd.Parameters.AddWithValue("$k", key);
        return cmd.ExecuteScalar() as string;
    }

    public void SetValue(string key, string value)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT INTO settings(key,value) VALUES($k,$v) ON CONFLICT(key) DO UPDATE SET value=excluded.value";
        cmd.Parameters.AddWithValue("$k", key);
        cmd.Parameters.AddWithValue("$v", value);
        cmd.ExecuteNonQuery();
    }

    // ---------- volania ----------

    public long InsertCall(Call call)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            INSERT INTO calls(patient_no,door_id,door_label,display_id,received_at,show_at,show_until,expires_at,source,source_file)
            VALUES($p,$d,$dl,$disp,$r,$sa,$su,$e,$src,$sf); SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("$p", call.PatientNo);
        cmd.Parameters.AddWithValue("$d", call.DoorId);
        cmd.Parameters.AddWithValue("$dl", call.DoorLabel);
        cmd.Parameters.AddWithValue("$disp", call.DisplayId);
        cmd.Parameters.AddWithValue("$r", call.ReceivedAt.ToString("O"));
        cmd.Parameters.AddWithValue("$sa", call.ShowAt.ToString("O"));
        cmd.Parameters.AddWithValue("$su", call.ShowUntil.ToString("O"));
        cmd.Parameters.AddWithValue("$e", (object?)call.ExpiresAt?.ToString("O") ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$src", call.Source);
        cmd.Parameters.AddWithValue("$sf", (object?)call.SourceFile ?? DBNull.Value);
        return Convert.ToInt64(cmd.ExecuteScalar());
    }

    public List<Call> GetCalls(DateTimeOffset? since, int limit = 200)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT id,patient_no,door_id,door_label,display_id,received_at,show_at,show_until,expires_at,source,source_file FROM calls "
                          + (since is null ? "" : "WHERE received_at >= $s ") + "ORDER BY id DESC LIMIT $l";
        if (since is not null) cmd.Parameters.AddWithValue("$s", since.Value.ToString("O"));
        cmd.Parameters.AddWithValue("$l", limit);
        using var r = cmd.ExecuteReader();
        var list = new List<Call>();
        while (r.Read())
        {
            list.Add(new Call
            {
                Id = r.GetInt64(0),
                PatientNo = r.GetString(1),
                DoorId = r.GetString(2),
                DoorLabel = r.GetString(3),
                DisplayId = r.GetString(4),
                ReceivedAt = DateTimeOffset.Parse(r.GetString(5)),
                ShowAt = DateTimeOffset.Parse(r.GetString(6)),
                ShowUntil = DateTimeOffset.Parse(r.GetString(7)),
                ExpiresAt = r.IsDBNull(8) ? null : DateTimeOffset.Parse(r.GetString(8)),
                Source = r.GetString(9),
                SourceFile = r.IsDBNull(10) ? null : r.GetString(10),
            });
        }
        return list;
    }

    public long CountCalls(DateTimeOffset since)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM calls WHERE received_at >= $s";
        cmd.Parameters.AddWithValue("$s", since.ToString("O"));
        return Convert.ToInt64(cmd.ExecuteScalar());
    }

    public int DeleteOlderThan(DateTimeOffset cutoff)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "DELETE FROM calls WHERE received_at < $c; DELETE FROM events WHERE time < $c;";
        cmd.Parameters.AddWithValue("$c", cutoff.ToString("O"));
        return cmd.ExecuteNonQuery();
    }

    // ---------- udalosti ----------

    public void AddEvent(HealthEvent e)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT INTO events(time,component,level,message) VALUES($t,$c,$l,$m)";
        cmd.Parameters.AddWithValue("$t", e.Time.ToString("O"));
        cmd.Parameters.AddWithValue("$c", e.Component);
        cmd.Parameters.AddWithValue("$l", e.Level);
        cmd.Parameters.AddWithValue("$m", e.Message);
        cmd.ExecuteNonQuery();
    }

    public List<HealthEvent> GetEvents(int limit = 100, string? minLevel = null)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT time,component,level,message FROM events "
                          + (minLevel is null ? "" : "WHERE level IN ('warning','error') ") + "ORDER BY id DESC LIMIT $l";
        cmd.Parameters.AddWithValue("$l", limit);
        using var r = cmd.ExecuteReader();
        var list = new List<HealthEvent>();
        while (r.Read())
            list.Add(new HealthEvent(DateTimeOffset.Parse(r.GetString(0)), r.GetString(1), r.GetString(2), r.GetString(3)));
        return list;
    }

    // ---------- médiá ----------

    public void UpsertMedia(MediaItem m)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            INSERT INTO media(id,name,kind,file_name,size_bytes,version,created_at,valid_from,valid_to,slide_count,placeholders,status,error)
            VALUES($id,$n,$k,$f,$s,$v,$c,$vf,$vt,$sc,$ph,$st,$er)
            ON CONFLICT(id) DO UPDATE SET name=excluded.name,kind=excluded.kind,file_name=excluded.file_name,size_bytes=excluded.size_bytes,
              version=excluded.version,valid_from=excluded.valid_from,valid_to=excluded.valid_to,slide_count=excluded.slide_count,
              placeholders=excluded.placeholders,status=excluded.status,error=excluded.error
            """;
        cmd.Parameters.AddWithValue("$id", m.Id);
        cmd.Parameters.AddWithValue("$n", m.Name);
        cmd.Parameters.AddWithValue("$k", m.Kind);
        cmd.Parameters.AddWithValue("$f", m.FileName);
        cmd.Parameters.AddWithValue("$s", m.SizeBytes);
        cmd.Parameters.AddWithValue("$v", m.Version);
        cmd.Parameters.AddWithValue("$c", m.CreatedAt.ToString("O"));
        cmd.Parameters.AddWithValue("$vf", (object?)m.ValidFrom?.ToString("O") ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$vt", (object?)m.ValidTo?.ToString("O") ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$sc", m.SlideCount);
        cmd.Parameters.AddWithValue("$ph", (object?)m.Placeholders ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$st", m.Status);
        cmd.Parameters.AddWithValue("$er", (object?)m.Error ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    public List<MediaItem> GetMedia()
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT id,name,kind,file_name,size_bytes,version,created_at,valid_from,valid_to,slide_count,placeholders,status,error FROM media ORDER BY created_at DESC";
        using var r = cmd.ExecuteReader();
        var list = new List<MediaItem>();
        while (r.Read())
        {
            list.Add(new MediaItem
            {
                Id = r.GetString(0),
                Name = r.GetString(1),
                Kind = r.GetString(2),
                FileName = r.GetString(3),
                SizeBytes = r.GetInt64(4),
                Version = r.GetInt32(5),
                CreatedAt = DateTimeOffset.Parse(r.GetString(6)),
                ValidFrom = r.IsDBNull(7) ? null : DateOnly.Parse(r.GetString(7)),
                ValidTo = r.IsDBNull(8) ? null : DateOnly.Parse(r.GetString(8)),
                SlideCount = r.GetInt32(9),
                Placeholders = r.IsDBNull(10) ? null : r.GetString(10),
                Status = r.GetString(11),
                Error = r.IsDBNull(12) ? null : r.GetString(12),
            });
        }
        return list;
    }

    public MediaItem? GetMedia(string id) => GetMedia().FirstOrDefault(m => m.Id == id);

    public bool DeleteMedia(string id)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "DELETE FROM media WHERE id=$id";
        cmd.Parameters.AddWithValue("$id", id);
        return cmd.ExecuteNonQuery() > 0;
    }
}
