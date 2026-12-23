using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;

namespace Daybook;

internal sealed record Entry(Guid Id, string Category, string Body);
internal sealed record Day(DateOnly Date, List<Entry> Entries, string? Sha = null, bool Pending = false,
    string? Attempt = null, string? Target = null)
{
    // A different repository or branch never inherits write authority from the last one.
    public Day ForTarget(string key) => key == Target ? this :
        (this with { Sha = null, Attempt = null, Target = key, Pending = Entries.Count > 0 });

    public Day CheckChanges()
    {
        var markdown = Markdown();
        string? desired = markdown == null ? null : GitHub.Blob(markdown);
        return this with { Pending = Attempt != null || desired != Sha };
    }
    public string PathOnGitHub => Date.ToString("'daily/'yyyy'/'MM'/'yyyy-MM-dd'.md'", CultureInfo.InvariantCulture);
    public string? Markdown()
    {
        if (Entries.Count == 0) return null;
        var md = new StringBuilder();
        md.Append($"# {Date:yyyy-MM-dd} · {Date.ToString("dddd", CultureInfo.GetCultureInfo("zh-CN"))}\n\n");
        md.Append($"共 {Entries.Count} 条记录\n");
        foreach (var e in Entries)
        {
            md.Append($"\n### {e.Category}\n\n");
            // Use a literal block so Markdown, mentions, links and pasted HTML stay inert.
            var literal = e.Body.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
            md.Append("<pre>").Append(literal).Append("</pre>\n");
        }
        return md.ToString();
    }
}

internal sealed class Journal
{
    static readonly JsonSerializerOptions Options = new() {
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All), WriteIndented = true,
        IgnoreReadOnlyProperties = true
    };
    public static readonly string[] Categories = ["日常", "学习", "工作", "运动", "娱乐"];
    public const int MaxEntry = 20000;
    readonly Dictionary<DateOnly, Day> days = new();
    public readonly string Root;
    public IEnumerable<Day> Days => days.Values;
    public IEnumerable<Day> Drafts => Days.Where(d => d.Pending).OrderByDescending(d => d.Date);
    public Day Get(DateOnly date) => days.TryGetValue(date, out var day) ? day : new Day(date, []);
    public IEnumerable<(DateOnly Date, Entry Entry)> Search(string term) =>
        Days.OrderByDescending(d => d.Date).SelectMany(d => d.Entries
        .Where(x => x.Body.Contains(term, StringComparison.OrdinalIgnoreCase) ||
            x.Category.Contains(term, StringComparison.OrdinalIgnoreCase) ||
            d.Date.ToString("yyyy-MM-dd").Contains(term))
        .Select(x => (d.Date, x)));
    public Journal(string path)
    {
        Root = path;
        Directory.CreateDirectory(Root);
        var legacy = new List<Day>();
        foreach (var file in Directory.EnumerateFiles(path, "????-??-??.json"))
        {
            using var json = JsonDocument.Parse(File.ReadAllText(file));
            var day = json.RootElement.Deserialize<Day>(Options);
            if (day == null || day.Entries == null || day.Entries.Any(e => e == null ||
                e.Body == null || !Categories.Contains(e.Category)) || day.Date.ToString("yyyy-MM-dd") != Path.GetFileNameWithoutExtension(file))
                throw new InvalidDataException("无法读取 " + Path.GetFileName(file));
            day = day.CheckChanges();
            days.Add(day.Date, day);
            // Older versions stored wall-clock times. Keep IDs, array order and the
            // last confirmed revision. Format changes wait for a manual submission.
            if (json.RootElement.TryGetProperty("Uploaded", out _) ||
                json.RootElement.GetProperty("Entries").EnumerateArray().Any(e => e.TryGetProperty("Created", out _)))
                legacy.Add(day);
        }
        foreach (var day in legacy) Persist(day);
    }
    public void Save(DateOnly date, Guid? id, string category, string body)
    {
        body = body.Trim().ReplaceLineEndings("\n");
        if (body.Length == 0 || body.Length > MaxEntry || !Categories.Contains(category))
            throw new ArgumentException("请填写 1 至 20000 字的内容，并选择分类。");
        var entries = new List<Entry>(Get(date).Entries);
        if (id == null) entries.Add(new Entry(Guid.NewGuid(), category, body));
        else
        {
            var index = entries.FindIndex(e => e.Id == id);
            if (index < 0) throw new InvalidOperationException("找不到要编辑的记录。");
            entries[index] = entries[index] with { Body = body, Category = category };
        }
        var next = Get(date) with { Entries = entries };
        Persist(next.CheckChanges());
    }

    public void Delete(DateOnly date, Guid id)
    {
        var day = Get(date);
        Persist((day with { Entries = day.Entries.Where(x => x.Id != id).ToList() }).CheckChanges());
    }

    // Keep the in-flight revision on disk before issuing the request. If the response
    // is lost, we can recognize our own previous write after a restart.
    public void BeginUpload(Day sent, string attempt, string? verifiedSha) =>
        Persist(Get(sent.Date) with { Target = sent.Target, Sha = verifiedSha, Attempt = attempt, Pending = true });

    public void Confirm(Day sent, string? sha)
    {
        var current = Get(sent.Date);
        Persist((current with { Target = sent.Target, Sha = sha, Attempt = null }).CheckChanges());
    }

    void Persist(Day day)
    {
        var file = Path.Combine(Root, $"{day.Date:yyyy-MM-dd}.json");
        var temp = file + ".tmp";
        using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(stream, day, Options);
            stream.Flush(true);
        }
        if (File.Exists(file)) File.Replace(temp, file, file + ".bak", true);
        else File.Move(temp, file);
        days[day.Date] = day;
    }
}
