using System.Text.Json;

namespace HibaIsland.Platform;

// Read only local rollout metadata. No connection to the agent, database or credentials.
internal sealed class CodexSessions(string home) : IWorkSource
{
    internal static CodexSessions Local() => new(Environment.GetEnvironmentVariable("CODEX_HOME") ??
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex"));
    private readonly string _root = Path.Combine(home, "sessions");
    private readonly Dictionary<string, Cursor> _files = [];
    private readonly object _gate = new();
    private FileSystemWatcher? _watch;
    private bool _disposed;
    public event Action? Changed;

    private void Watch()
    {
        lock (_gate)
        {
            if (_watch != null || _disposed) return;
            try
            {
                _watch = new(_root, "rollout-*.jsonl") { IncludeSubdirectories = true,
                    NotifyFilter = NotifyFilters.Size | NotifyFilters.FileName };
                _watch.Changed += (_, _) => Changed?.Invoke();
                _watch.Created += (_, _) => Changed?.Invoke();
                _watch.EnableRaisingEvents = true;
            }
            catch (IOException) { _watch?.Dispose(); _watch = null; }
        }
    }

    public BackgroundWork[] Read(DateTimeOffset now, int retainSeconds)
    {
        if (!Directory.Exists(_root)) throw new DirectoryNotFoundException();
        Watch();
        var paths = new DirectoryInfo(_root).EnumerateFiles("rollout-*.jsonl",
            new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint })
            .Where(f => now.UtcDateTime - f.LastWriteTimeUtc < TimeSpan.FromMinutes(15))
            .Select(f => f.FullName).ToHashSet();
        foreach (var old in _files.Keys.Except(paths).ToArray()) _files.Remove(old);
        List<BackgroundWork> result = [];
        foreach (var path in paths)
        {
            if (!_files.TryGetValue(path, out var cursor)) _files[path] = cursor = new();
            cursor.Update(path);
            if (cursor.Item is not { } work) continue;
            var age = now - work.Updated;
            if (work.Phase is WorkPhase.Done or WorkPhase.Failed && age.TotalSeconds >= retainSeconds) continue;
            if (work.Title == "" && cursor.Thread != "" && !cursor.Lookup)
            {
                cursor.Lookup = true;
                cursor.Item = work = work with { Title = Title(cursor.Thread) };
            }
            result.Add(work);
        }
        return result.OrderByDescending(x => x.Phase == WorkPhase.Waiting)
            .ThenBy(x => x.Phase is WorkPhase.Done or WorkPhase.Failed).ThenByDescending(x => x.Started).ToArray();
    }

    private static FileStream Open(string path) => new(path, FileMode.Open, FileAccess.Read,
        FileShare.ReadWrite | FileShare.Delete);
    private string Title(string id)
    {
        string title = "";
        try
        {
            using var reader = new StreamReader(Open(Path.Combine(home, "session_index.jsonl")));
            while (reader.ReadLine() is { } line)
            {
                if (!line.Contains(id, StringComparison.Ordinal)) continue;
                using var doc = JsonDocument.Parse(line);
                if (Field(doc.RootElement, "id") == id) title = Field(doc.RootElement, "thread_name");
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        return title;
    }

    private static string Field(JsonElement obj, string key) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(key, out var value)
        && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";

    internal sealed class Cursor
    {
        private long _position;
        private string _project = "";
        internal string Thread = "";
        internal bool Lookup;
        internal BackgroundWork? Item;
        internal void Update(string path)
        {
            using var stream = Open(path);
            if (stream.Length < _position) { _position = 0; Item = null; Thread = _project = ""; }
            if (stream.Length == _position) return;
            stream.Position = _position;
            // Commit only complete records. Byte offsets also handle UTF-8, CRLF and split writes.
            var buffer = new byte[32768];
            using var line = new MemoryStream();
            int read;
            while ((read = stream.Read(buffer)) > 0)
            {
                int start = 0;
                for (int i = 0; i < read; i++)
                {
                    if (buffer[i] != 10) continue;
                    line.Write(buffer, start, i - start);
                    var prefix = line.GetBuffer().AsSpan(0, Math.Min(120, (int)line.Length));
                    if (prefix.IndexOf("\"event_msg\""u8) >= 0 || prefix.IndexOf("\"session_meta\""u8) >= 0)
                        Parse(System.Text.Encoding.UTF8.GetString(line.GetBuffer(), 0, (int)line.Length));
                    line.SetLength(0);
                    start = i + 1;
                    _position = stream.Position - read + start;
                }
                line.Write(buffer, start, read - start);
            }
        }

        internal void Parse(string line)
        {
            try
            {
                using var doc = JsonDocument.Parse(line);
                var root = doc.RootElement;
                if (!root.TryGetProperty("payload", out var p) || p.ValueKind != JsonValueKind.Object) return;
                if (Field(root,"type") == "session_meta")
                {
                    Thread = Field(p,"id");
                    _project = Path.GetFileName(Path.TrimEndingDirectorySeparator(Field(p,"cwd")));
                    return;
                }
                if (Field(root,"type") != "event_msg" ||
                    !DateTimeOffset.TryParse(Field(root,"timestamp"), out var at)) return;
                var kind = Field(p,"type");
                var id = Field(p,"turn_id");
                if (kind is "task_started" or "turn_started" && id != "")
                {
                    Lookup = false;
                    Item = new("Codex", id, _project, "", at, at);
                    return;
                }
                if (Item is not { } work || (id != "" && id != work.Id) ||
                    work.Phase is WorkPhase.Done or WorkPhase.Failed) return;
                switch (kind)
                {
                    case "turn_aborted": Item = null; break;
                    case "task_complete": case "turn_complete":
                        Item = work with { Updated = at, Phase = WorkPhase.Done }; break;
                    case "error":
                        Item = work with { Updated = at, Phase = WorkPhase.Failed }; break;
                    case "exec_approval_request": case "apply_patch_approval_request": case "request_permissions":
                        Item = work with { Updated = at, Phase = WorkPhase.Waiting }; break;
                    case "plan_update" when p.TryGetProperty("plan", out var plan) && plan.ValueKind == JsonValueKind.Array:
                        var steps = plan.EnumerateArray().Select(s => new WorkStep(Field(s,"step"),
                            Field(s,"status") == "completed", Field(s,"status") is "in_progress" or "inProgress"))
                            .Where(s => s.Name.Length > 0).ToArray();
                        Item = work with { Steps = steps, Updated = at, Phase = WorkPhase.Running,
                            Stage = steps.FirstOrDefault(s => s.Current)?.Name ?? "" };
                        break;
                    case "item_started": case "item_completed":
                        if (!p.TryGetProperty("item", out var item)) break;
                        var stage = Field(item,"type") switch
                        {
                            "CommandExecution" => "Команда", "FileChange" => "Правки",
                            "McpToolCall" => "Инструмент", "ImageView" => "Просмотр",
                            "AgentMessage" => "Ответ", "Reasoning" => "Анализ", _ => ""
                        };
                        stage = work.Steps?.FirstOrDefault(s => s.Current)?.Name ?? stage;
                        if (stage != "" && (work.Stage != stage || work.Phase == WorkPhase.Waiting))
                            Item = work with { Updated = at, Stage = stage, Phase = WorkPhase.Running };
                        break;
                }
            }
            catch (JsonException) { }
        }
    }

    public void Dispose()
    {
        lock (_gate) { _disposed = true; _watch?.Dispose(); }
    }
}
