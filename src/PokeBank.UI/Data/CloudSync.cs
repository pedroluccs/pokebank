using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PokeBank.UI.Data;

/// <summary>Sincroniza o banco local com o Supabase do usuário. Cada linha é independente: a mais nova vence.</summary>
public sealed class CloudSync(BrowserStore store, Library library) : IDisposable
{
    private const int Page = 100;
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(90) };
    private readonly SemaphoreSlim _gate = new(1, 1);
    private Config _config = new();
    private string _access = "";
    private DateTimeOffset _accessUntil;
    private CancellationTokenSource? _soon;

    public event Action? Changed;
    public bool Configured => _config.Url.Length > 0;
    public bool SignedIn => _config.Refresh.Length > 0;
    public string Url => _config.Url;
    public string Email => _config.Email;
    public bool Busy { get; private set; }
    public string Error { get; private set; } = "";
    public DateTime? LastSync { get; private set; }

    private sealed class Config
    {
        public string Url { get; set; } = "";
        public string Key { get; set; } = "";
        public string Email { get; set; } = "";
        public string Refresh { get; set; } = "";
        public string Cursor { get; set; } = "1970-01-01T00:00:00Z";
    }

    private sealed class Row
    {
        [JsonPropertyName("id")] public string Id { get; set; } = "";
        [JsonPropertyName("data")] public string Data { get; set; } = "";
        [JsonPropertyName("updated_at")] public long UpdatedAt { get; set; }
        [JsonPropertyName("deleted")] public bool Deleted { get; set; }
        [JsonPropertyName("server_at"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? ServerAt { get; set; }
    }

    private sealed class Session
    {
        [JsonPropertyName("access_token")] public string? Access { get; set; }
        [JsonPropertyName("refresh_token")] public string? Refresh { get; set; }
        [JsonPropertyName("expires_in")] public int ExpiresIn { get; set; }
    }

    public async Task StartAsync()
    {
        if (await store.GetAsync("cloud") is { } saved) _config = JsonSerializer.Deserialize<Config>(saved)!;
        library.Dirtied += SyncSoon;
        if (SignedIn) await SyncAsync();
    }

    private Task SaveConfig() => store.SetAsync("cloud", JsonSerializer.Serialize(_config));

    public async Task ConfigureAsync(string url, string key)
    {
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) || (uri.Scheme != "https" && !uri.IsLoopback)) throw new InvalidOperationException("O endereço precisa começar com https://");
        key = key[(key.IndexOf('=') + 1)..].Trim().Trim('"', '\''); // aceita a linha inteira do .env.local
        if (key.Length < 20) throw new InvalidOperationException("Cole a chave pública (publishable ou anon) do projeto.");
        if (key.Contains("sb_secret_") || IsServiceRole(key)) throw new InvalidOperationException("Essa é a chave secreta. Use a pública (publishable ou anon), nunca a secreta.");
        var root = uri.GetLeftPart(UriPartial.Authority);
        using (var request = new HttpRequestMessage(HttpMethod.Get, $"{root}/auth/v1/settings"))
        {
            request.Headers.Add("apikey", key);
            using var response = await _http.SendAsync(request);
            if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized) throw new InvalidOperationException(BadKey);
        }
        _config = new Config { Url = root, Key = key };
        await SaveConfig();
        Changed?.Invoke();
    }

    private const string BadKey = "O Supabase não reconheceu a chave. Copie de novo a chave publishable inteira, deste mesmo projeto.";

    private static bool IsServiceRole(string key)
    {
        var parts = key.Trim().Split('.');
        if (parts.Length != 3) return false;
        try
        {
            var body = parts[1].Replace('-', '+').Replace('_', '/');
            body += new string('=', (4 - body.Length % 4) % 4);
            return System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(body)).Contains("service_role");
        }
        catch (FormatException) { return false; }
    }

    public async Task SignInAsync(string email, string password, bool create)
    {
        var session = await AuthAsync(create ? "signup" : "token?grant_type=password", new { email, password });
        if (session.Access is null) throw new InvalidOperationException("Conta criada. Confirme pelo link no seu e-mail e depois entre.");
        _config.Email = email;
        _config.Cursor = new Config().Cursor;
        Accept(session);
        await SaveConfig();
        // Conta nova neste aparelho: tudo o que já existe aqui precisa subir.
        var local = await store.AllAsync();
        foreach (var rec in local) rec.Dirty = true;
        await store.PutAsync(local);
        await SyncAsync();
    }

    public async Task SignOutAsync()
    {
        _config.Refresh = _config.Email = _access = "";
        await SaveConfig();
        Changed?.Invoke();
    }

    private void Accept(Session s)
    {
        _access = s.Access!;
        _config.Refresh = s.Refresh!;
        _accessUntil = DateTimeOffset.UtcNow.AddSeconds(s.ExpiresIn - 60);
    }

    private async Task<Session> AuthAsync(string path, object body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{_config.Url}/auth/v1/{path}") { Content = JsonContent.Create(body) };
        request.Headers.Add("apikey", _config.Key);
        using var response = await _http.SendAsync(request);
        if (response.IsSuccessStatusCode) return (await response.Content.ReadFromJsonAsync<Session>())!;
        var text = await response.Content.ReadAsStringAsync();
        throw new InvalidOperationException(text switch
        {
            _ when text.Contains("Invalid API key") => BadKey + " Use Trocar projeto.",
            _ when text.Contains("invalid_credentials") => "E-mail ou senha incorretos.",
            _ when text.Contains("email_not_confirmed") => "Confirme a conta pelo link no seu e-mail antes de entrar.",
            _ when text.Contains("user_already_exists") => "Já existe uma conta com esse e-mail. Use Entrar.",
            _ when text.Contains("weak_password") => "Senha fraca. Use pelo menos 6 caracteres.",
            _ when text.Contains("refresh_token") => "Sua sessão expirou. Entre de novo.",
            _ => $"O Supabase recusou o login (erro {(int)response.StatusCode}).",
        });
    }

    private void SyncSoon()
    {
        if (!SignedIn) return;
        _soon?.Cancel();
        var cts = _soon = new CancellationTokenSource();
        _ = Later();
        async Task Later()
        {
            try { await Task.Delay(4000, cts.Token); } catch (TaskCanceledException) { return; }
            await SyncAsync();
        }
    }

    /// <summary>Recebe o que há de novo e envia o que mudou aqui. Erros ficam em <see cref="Error"/>.</summary>
    public async Task SyncAsync()
    {
        if (!SignedIn) return;
        await _gate.WaitAsync();
        (Busy, Error) = (true, "");
        Changed?.Invoke();
        try
        {
            if (DateTimeOffset.UtcNow >= _accessUntil)
            {
                Accept(await AuthAsync("token?grant_type=refresh_token", new { refresh_token = _config.Refresh }));
                await SaveConfig(); // o token de renovação só vale uma vez
            }
            await PullAsync();
            await PushAsync();
            LastSync = DateTime.Now;
        }
        catch (HttpRequestException e) when (e.StatusCode is null) { Error = "Sem conexão. Suas mudanças estão salvas neste aparelho."; }
        catch (HttpRequestException e) when ((int)e.StatusCode! == 404) { Error = "Tabela não encontrada. Rode o supabase/schema.sql no seu projeto."; }
        catch (HttpRequestException e) { Error = $"O Supabase respondeu com erro {(int)e.StatusCode!}."; }
        catch (TaskCanceledException) { Error = "O Supabase demorou demais para responder."; }
        catch (InvalidOperationException e) { Error = e.Message; }
        finally
        {
            Busy = false;
            _gate.Release();
            Changed?.Invoke();
        }
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, object? body = null)
    {
        using var request = new HttpRequestMessage(method, $"{_config.Url}/rest/v1/records{path}");
        request.Headers.Add("apikey", _config.Key);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _access);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
            request.Headers.Add("Prefer", "resolution=merge-duplicates,return=minimal");
        }
        var response = await _http.SendAsync(request);
        return response.EnsureSuccessStatusCode();
    }

    private async Task PullAsync()
    {
        var local = (await store.AllAsync()).ToDictionary(r => r.Key);
        // Volta 1 minuto: uma gravação de outro aparelho pode ter sido confirmada fora de ordem.
        var since = DateTimeOffset.Parse(_config.Cursor).AddMinutes(-1).UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.ffffffZ");
        var newest = _config.Cursor;
        for (var offset = 0; ; offset += Page)
        {
            using var response = await SendAsync(HttpMethod.Get,
                $"?select=id,data,updated_at,deleted,server_at&server_at=gte.{since}&order=server_at,id&limit={Page}&offset={offset}");
            var rows = (await response.Content.ReadFromJsonAsync<List<Row>>())!;
            var fresh = new List<Rec>();
            foreach (var row in rows)
            {
                newest = row.ServerAt!;
                var mine = local.GetValueOrDefault(row.Id);
                if (mine is not null && mine.UpdatedAt >= row.UpdatedAt) continue;
                // Os dois lados mudaram o mesmo save: a versão daqui perde, mas fica nos backups.
                if (mine is { Dirty: true, Deleted: false } && row.Id.StartsWith("save:"))
                    await store.BackupAsync(row.Id[5..], "Substituído por outro aparelho", mine.Read<SaveDoc>().Bytes);
                fresh.Add(new Rec { Key = row.Id, Data = row.Data, UpdatedAt = row.UpdatedAt, Deleted = row.Deleted });
            }
            await library.ReceiveAsync(fresh);
            if (rows.Count < Page) break;
        }
        _config.Cursor = newest;
        await SaveConfig();
    }

    private async Task PushAsync()
    {
        var dirty = (await store.AllAsync()).Where(r => r.Dirty).ToList();
        while (dirty.Count > 0)
        {
            // Lotes de até 2 MB: saves do Switch passam disso e vão sozinhos.
            var batch = new List<Rec>();
            for (var size = 0; dirty.Count > 0 && batch.Count < Page && (batch.Count == 0 || size + dirty[0].Data.Length < 2_000_000); dirty.RemoveAt(0))
            {
                batch.Add(dirty[0]);
                size += dirty[0].Data.Length;
            }
            using var _ = await SendAsync(HttpMethod.Post, "?on_conflict=user_id,id",
                batch.Select(r => new Row { Id = r.Key, Data = r.Data, UpdatedAt = r.UpdatedAt, Deleted = r.Deleted }));
            await store.SentAsync(batch);
        }
    }

    public void Dispose()
    {
        library.Dirtied -= SyncSoon;
        _http.Dispose();
    }
}
