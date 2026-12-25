using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

using Microsoft.JSInterop;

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

    // ── FullDex ──

    public string DexUrl => $"{_config.Url}/functions/v1/fulldex/";
    private string _user = "";

    /// <summary>Troca um save do FullDex só se ele ainda for o que lemos. Falso: mudou nesse meio tempo.</summary>
    private async Task<bool> SendDexAsync(Rec rec, long? was)
    {
        try
        {
            using var response = was is { } at
                ? await SendAsync(HttpMethod.Patch, $"?id=eq.{Uri.EscapeDataString(rec.Key)}&updated_at=eq.{at}&select=id",
                    new { data = rec.Data, updated_at = rec.UpdatedAt, deleted = false }, "return=representation")
                : await SendAsync(HttpMethod.Post, "?select=id", new { id = rec.Key, data = rec.Data, updated_at = rec.UpdatedAt }, "return=representation");
            return (await response.Content.ReadFromJsonAsync<List<Row>>())!.Count == 1;
        }
        catch (HttpRequestException e) when (e.StatusCode == System.Net.HttpStatusCode.Conflict) { return false; }
    }

    /// <summary>Confere a função do Supabase e devolve o cloud.ini pronto.</summary>
    public async Task<string> DexIniAsync(bool newKey)
    {
        if (newKey || library.DexKey.Length == 0) await library.NewDexKeyAsync();
        await SyncAsync(); // a senha precisa estar na nuvem antes do primeiro acesso
        if (Error.Length > 0) throw new InvalidOperationException(Error);
        using var request = new HttpRequestMessage(HttpMethod.Get, DexUrl);
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic",
            Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes($"{_user}:{library.DexKey}")));
        HttpResponseMessage response;
        try { response = await _http.SendAsync(request); }
        // Sem a função, o Supabase responde sem liberar o navegador, e isso chega aqui como falha de rede.
        catch (HttpRequestException) { throw new InvalidOperationException("Não encontrei a função fulldex no seu Supabase. Confira se ela foi criada com esse nome e se Verify JWT está desligado."); }
        using (response)
        {
            var text = await response.Content.ReadAsStringAsync();
            if (response.IsSuccessStatusCode && text == "ok") return Engine.FullDex.CloudIni(DexUrl, _user, library.DexKey);
            throw new InvalidOperationException((int)response.StatusCode switch
            {
                404 => "A função fulldex ainda não existe no seu Supabase. Crie com esse nome exato.",
                401 => "O Supabase barrou o acesso. Desligue Verify JWT nas configurações da função fulldex.",
                502 when text.Contains("42501") => "A função não tem permissão na tabela. Rode de novo o supabase/schema.sql no SQL Editor.",
                _ => $"A função fulldex respondeu com erro {(int)response.StatusCode}. {text}",
            });
        }
    }

    // O endereço do usuário na nuvem vem dentro do token de acesso.
    private static string UserOf(string access)
    {
        var body = access.Split('.')[1].Replace('-', '+').Replace('_', '/');
        using var json = JsonDocument.Parse(Convert.FromBase64String(body + new string('=', (4 - body.Length % 4) % 4)));
        return json.RootElement.GetProperty("sub").GetString()!;
    }

    private DotNetObjectReference<CloudSync>? _self;

    /// <summary>Voltar para o app depois de jogar busca o que mudou.</summary>
    [JSInvokable]
    public Task Shown() => SignedIn && !Busy && LastSync is { } last && DateTime.Now - last > TimeSpan.FromSeconds(20) ? SyncAsync() : Task.CompletedTask;

    public async Task StartAsync()
    {
        if (await store.GetAsync("cloud") is { } saved) _config = JsonSerializer.Deserialize<Config>(saved)!;
        library.Dirtied += SyncSoon;
        await store.OnShownAsync(_self = DotNetObjectReference.Create(this));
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
        _user = UserOf(_access);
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
            await library.MeetDexAsync(SendDexAsync);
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

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, object? body = null, string prefer = "resolution=merge-duplicates,return=minimal")
    {
        using var request = new HttpRequestMessage(method, $"{_config.Url}/rest/v1/records{path}");
        request.Headers.Add("apikey", _config.Key);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _access);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
            request.Headers.Add("Prefer", prefer);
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
        _self?.Dispose();
        _http.Dispose();
    }
}
