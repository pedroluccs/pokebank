using Microsoft.JSInterop;

namespace PokeBank.UI.Data;

public sealed class FoundFile
{
    public int Index { get; set; }
    public string Path { get; set; } = "";
    public long Size { get; set; }
}

public sealed class PickedFile
{
    public string Name { get; set; } = "";
    public byte[] Bytes { get; set; } = [];
    public int Index { get; set; }
}

public sealed class DriveFile
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
}

/// <summary>Ponte para o pokebank.js: IndexedDB, arquivos do aparelho e Google Drive.</summary>
public sealed class BrowserStore(IJSRuntime js)
{
    private Task<IJSObjectReference>? _module;
    private Task<IJSObjectReference> Module => _module ??= js.InvokeAsync<IJSObjectReference>("import", "./_content/PokeBank.UI/pokebank.js").AsTask();

    private async Task<T> Call<T>(string name, params object?[] args) => await (await Module).InvokeAsync<T>(name, args);
    private async Task Call(string name, params object?[] args) => await (await Module).InvokeVoidAsync(name, args);

    public Task<List<Rec>> AllAsync() => Call<List<Rec>>("all");
    public Task PutAsync(IEnumerable<Rec> recs) => Call("put", recs);
    /// <summary>Marca como enviadas, exceto as que mudaram de novo enquanto eram enviadas.</summary>
    public Task SentAsync(IEnumerable<Rec> recs) => Call("sent", recs.Select(r => new { r.Key, r.UpdatedAt }));

    public Task<string?> GetAsync(string key) => Call<string?>("kvGet", key);
    public Task SetAsync(string key, string? value) => Call("kvSet", key, value);

    public Task BackupAsync(string saveId, string reason, byte[] bytes) => Call("backup", saveId, reason, bytes);
    public Task<List<BackupInfo>> BackupsAsync(string saveId) => Call<List<BackupInfo>>("backups", saveId);
    public Task<byte[]> BackupBytesAsync(int id) => Call<byte[]>("backupBytes", id);

    // Arquivos ligados (só Chrome e Edge no computador)
    public Task<bool> CanLinkAsync() => Call<bool>("canLink");
    public Task<string?> PickFileAsync() => Call<string?>("pickFile");
    public Task<List<FoundFile>?> PickFolderAsync() => Call<List<FoundFile>?>("pickFolder");
    public Task<byte[]> ReadPickedAsync(int index) => Call<byte[]>("readPicked", index);
    public Task LinkAsync(string saveId, int index, byte[] bytes) => Call("link", saveId, index, bytes);
    public Task<string?> LinkedAsync(string saveId) => Call<string?>("linked", saveId);
    public Task<byte[]> ReadLinkedAsync(string saveId) => Call<byte[]>("readLinked", saveId);
    /// <summary>"ok", ou "changed" quando o arquivo mudou desde a última leitura.</summary>
    public Task<string> WriteLinkedAsync(string saveId, byte[] bytes, bool force) => Call<string>("writeLinked", saveId, bytes, force);

    public Task DownloadAsync(string name, byte[] bytes) => Call("download", name, bytes);
    public Task OnShownAsync(DotNetObjectReference<CloudSync> app) => Call("onShown", app);
    public Task CopyAsync(string text) => Call("copy", text);

    public Task DriveUploadAsync(string clientId, string name, string json) => Call("driveUpload", clientId, name, json);
    public Task<List<DriveFile>> DriveListAsync(string clientId) => Call<List<DriveFile>>("driveList", clientId);
    public Task<string> DriveReadAsync(string clientId, string id) => Call<string>("driveRead", clientId, id);
}

/// <summary>O que muda entre o navegador e os apps de Windows, Android e iOS.</summary>
public interface IPlatform
{
    /// <summary>Dentro de um app. O Google não permite login em WebView, então o Drive só funciona no navegador.</summary>
    bool IsApp { get; }
    Task SaveFileAsync(string name, byte[] bytes);
    /// <summary>Aberto dentro do FullDex, que tem um lugar para onde voltar.</summary>
    bool CanLeave => false;
    void Leave() { }
}
