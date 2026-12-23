using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Daybook;

internal sealed class SyncProblem(string message) : Exception(message);
internal sealed record RemoteFile(string Sha, string Body);

internal sealed class GitHub : IDisposable
{
    // The optional profile, including the token, is protected for this Windows user.
    sealed class Profile
    {
        public required string Repository { get; init; }
        public required string Token { get; init; }
        public required long Id { get; init; }
        public required string Branch { get; init; }
    }
    readonly HttpClient client;
    readonly string? profilePath;
    Profile? profile;
    bool ready;
    public bool Connected => profile != null;
    public string Repository => profile?.Repository ?? "";
    public string Site => "https://github.com/" + Repository;
    public string Target => profile == null ? "" : $"{profile.Id}/{profile.Branch}";
    string Api => "https://api.github.com/repos/" + Repository;
    string Branch => profile!.Branch;
    public bool RestoreFailed { get; private set; }

    public GitHub(string? profilePath = null, HttpMessageHandler? handler = null)
    {
        this.profilePath = profilePath;
        client = new HttpClient(handler ?? new HttpClientHandler { AllowAutoRedirect = false });
        client.Timeout = TimeSpan.FromSeconds(25);
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Daybook/1.0");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        if (profilePath == null || !File.Exists(profilePath)) return;
        try
        {
            var clear = ProtectedData.Unprotect(File.ReadAllBytes(profilePath), null, DataProtectionScope.CurrentUser);
            try
            {
                var saved = JsonSerializer.Deserialize<Profile>(clear);
                if (saved == null || !ValidName(saved.Repository) || string.IsNullOrWhiteSpace(saved.Token)
                    || saved.Id < 1 || string.IsNullOrWhiteSpace(saved.Branch)) throw new InvalidDataException();
                profile = saved;
            }
            finally { CryptographicOperations.ZeroMemory(clear); }
        }
        catch (Exception) { RestoreFailed = true; }
    }
    public static bool ValidName(string? name) =>
        name != null && Regex.IsMatch(name, @"\A[a-zA-Z0-9][a-zA-Z0-9-]{0,38}/[a-zA-Z0-9_.-]{1,100}\z")
        && name.Split('/')[1] is not ("." or "..");

    public async Task Connect(string repository, string token, bool remember, CancellationToken cancel)
    {
        repository = repository.Trim();
        token = token.Trim();
        if (!ValidName(repository)) throw new SyncProblem("请按 用户名/仓库名 填写，不要粘贴网址。");
        if (string.IsNullOrWhiteSpace(token) || token.Any(c => c <= 32 || c > 126))
            throw new SyncProblem("请输入有效的个人访问令牌。");
        var verified = await Inspect(repository, token, cancel);
        if (profilePath != null)
        {
            if (remember)
            {
                var clear = JsonSerializer.SerializeToUtf8Bytes(verified);
                try
                {
                    var data = ProtectedData.Protect(clear, null, DataProtectionScope.CurrentUser);
                    File.WriteAllBytes(profilePath + ".tmp", data);
                    File.Move(profilePath + ".tmp", profilePath, true);
                }
                finally { CryptographicOperations.ZeroMemory(clear); }
            }
            else ForgetFile();
        }
        profile = verified;
        RestoreFailed = false;
        ready = false;
    }
    void ForgetFile()
    {
        if (profilePath == null) return;
        File.Delete(profilePath);
        File.Delete(profilePath + ".tmp");
    }
    public void Disconnect()
    {
        ForgetFile();
        profile = null;
        ready = false;
        RestoreFailed = false;
    }
    async Task<Profile> Inspect(string repository, string token, CancellationToken cancel)
    {
        var user = await Request(HttpMethod.Get, "https://api.github.com/user", null, cancel, tokenOverride: token);
        if (!string.Equals(user.GetProperty("login").GetString(), repository.Split('/')[0], StringComparison.OrdinalIgnoreCase))
            throw new SyncProblem("请选择当前 GitHub 账号名下的私有仓库。");
        var repo = await Request(HttpMethod.Get, "https://api.github.com/repos/" + repository, null, cancel, tokenOverride: token);
        if (repo.GetProperty("private").ValueKind != JsonValueKind.True ||
            !string.Equals(repo.GetProperty("full_name").GetString(), repository, StringComparison.OrdinalIgnoreCase) ||
            !repo.GetProperty("permissions").GetProperty("push").GetBoolean() ||
            (repo.TryGetProperty("archived", out var archived) && archived.GetBoolean()))
            throw new SyncProblem("只支持你自己的可写私有仓库，请核对仓库名、可见性与权限。");
        string? branch = repo.GetProperty("default_branch").GetString();
        if (string.IsNullOrWhiteSpace(branch)) throw new SyncProblem("请先为仓库创建默认分支。");
        return new Profile { Repository = repository, Token = token, Id = repo.GetProperty("id").GetInt64(), Branch = branch };
    }
    public async Task Verify(CancellationToken cancel)
    {
        ready = false;
        var saved = profile ?? throw new SyncProblem("请先连接 GitHub 私有仓库。");
        var current = await Inspect(saved.Repository, saved.Token, cancel);
        if (current.Id != saved.Id || current.Branch != saved.Branch)
            throw new SyncProblem("仓库或默认分支发生变化，请确认后重新连接。");
        ready = true;
    }
    public void Dispose() => client.Dispose();

    public async Task<RemoteFile?> Read(string path, CancellationToken cancel)
    {
        if (!ready) throw new InvalidOperationException();
        var json = await Request(HttpMethod.Get, $"{Api}/contents/{path}?ref={Uri.EscapeDataString(Branch)}", null, cancel, true);
        if (json.ValueKind == JsonValueKind.Undefined) return null;
        if (json.GetProperty("type").GetString() != "file" ||
            json.GetProperty("encoding").GetString() != "base64")
            throw new SyncProblem("远端文件格式异常或文件过大，已保留本地记录。");
        return new RemoteFile(json.GetProperty("sha").GetString()!,
            Encoding.UTF8.GetString(Convert.FromBase64String(json.GetProperty("content").GetString()!)));
    }
    public static string Blob(string body)
    {
        // GitHub Contents uses the Git blob identifier for optimistic concurrency.
        var raw = Encoding.UTF8.GetBytes(body);
        return Convert.ToHexStringLower(SHA1.HashData([..Encoding.ASCII.GetBytes($"blob {raw.Length}\0"), ..raw]));
    }
    public async Task<string?> Write(string path, string? text, string? sha, string message, CancellationToken cancel)
    {
        if (!ready) throw new InvalidOperationException();
        var payload = new Dictionary<string, string> { ["message"] = message, ["branch"] = Branch };
        if (sha != null) payload["sha"] = sha;
        if (text != null) payload["content"] = Convert.ToBase64String(Encoding.UTF8.GetBytes(text));
        var json = await Request(text == null ? HttpMethod.Delete : HttpMethod.Put,
            $"{Api}/contents/{path}", payload, cancel);
        if (text == null) return null;
        var next = json.GetProperty("content").GetProperty("sha").GetString();
        if (next != Blob(text)) throw new SyncProblem("无法确认 GitHub 文件版本。请再次点击“提交当天”核对。");
        return next;
    }

    async Task<JsonElement> Request(HttpMethod method, string url, object? payload, CancellationToken cancel, bool missingOk=false, string? tokenOverride = null)
    {
        using var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokenOverride ?? profile!.Token);
        if (payload != null) request.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8,"application/json");
        using var result = await client.SendAsync(request, cancel);
        if (missingOk && result.StatusCode == HttpStatusCode.NotFound) return default;
        if (!result.IsSuccessStatusCode)
            throw new SyncProblem((int)result.StatusCode switch {
                401 => "授权已失效，请使用有效令牌重新连接。",
                403 or 429 => "GitHub 暂时限制了请求，或当前账号缺少仓库写入权限。",
                404 => "找不到指定的私有仓库，请检查仓库名和令牌权限。",
                409 or 422 => "GitHub 文件版本有变化，已保留本地记录。请核对后再次提交。",
                _ => $"GitHub 暂时不可用（HTTP {(int)result.StatusCode}）。"
            });
        using var doc = JsonDocument.Parse(await result.Content.ReadAsStringAsync(cancel));
        return doc.RootElement.Clone();
    }
}

internal sealed class Uploader(Journal journal, GitHub hub)
{
    public async Task Upload(Day sent, CancellationToken cancel)
    {
        sent = sent.ForTarget(hub.Target);
        if (!sent.Pending) return;
        var path = sent.PathOnGitHub;
        var markdown = sent.Markdown();
        if (markdown != null && Encoding.UTF8.GetByteCount(markdown) > 900_000)
            throw new SyncProblem("当天记录过大，请使用本地导出或缩短内容。");
        var remote = await hub.Read(path, cancel);
        if (remote?.Body == markdown)
        {
            journal.Confirm(sent, remote?.Sha);
            return;
        }
        if (remote?.Sha != sent.Sha && (remote?.Sha ?? "deleted") != sent.Attempt)
            throw new SyncProblem($"{sent.Date:yyyy-MM-dd} 的远端文件已另行修改。为避免覆盖，已暂停这一天的上传。");
        journal.BeginUpload(sent, markdown == null ? "deleted" : GitHub.Blob(markdown), remote?.Sha);
        var sha = await hub.Write(path, markdown, remote?.Sha, $"提交每日总结 · {sent.Date:yyyy-MM-dd}", cancel);
        journal.Confirm(sent, sha);
    }
}
