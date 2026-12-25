using System.Security.Cryptography;
using System.Text;
using PokeBank.Engine;

namespace PokeBank.UI.Data;

/// <summary>Um save na nuvem do FullDex.</summary>
public sealed class DexSave(string name, Rec rec)
{
    public string Name { get; } = name;
    public long UpdatedAt { get; } = rec.UpdatedAt;
    public bool Deleted { get; } = rec.Deleted;
    public DexDoc Doc { get; } = rec.Deleted ? new() : rec.Read<DexDoc>();
    /// <summary>Por que o PokeBank não abre este save, ou null.</summary>
    public string? Refusal { get; set; }
}

/// <summary>Os saves do FullDex: chegam pela sincronização e aqui se juntam aos do PokeBank.</summary>
public sealed partial class Library
{
    private readonly Dictionary<string, DexSave> _dex = [];

    public string DexKey { get; private set; } = "";
    public IEnumerable<DexSave> DexSaves => _dex.Values.Where(d => !d.Deleted).OrderBy(d => d.Name);
    public SaveEntry? EntryOf(DexSave dex) => _saves.Values.FirstOrDefault(s => s.Doc.Dex == dex.Name);

    // Estas linhas espelham a nuvem do FullDex: não entram no backup, senão restaurar mexeria nos jogos.
    private static bool IsDexOnly(string key) => key.StartsWith("fulldex:") || key.StartsWith("key:");

    // Igual em todos os aparelhos, para dois não criarem o mesmo save duas vezes.
    private static string DexId(string name) => "fd" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(name)))[..30];

    public Task NewDexKeyAsync() => PutAsync(Rec.Of("key:fulldex", new DexKey { Key = RandomNumberGenerator.GetString("abcdefghijkmnpqrstuvwxyz23456789", 28) }));

    /// <summary>Como este save está em relação ao FullDex, ou null se não está ligado a ele.</summary>
    public DexStep? DexStepOf(SaveEntry entry) => entry.Doc.Dex.Length > 0 && _dex.GetValueOrDefault(entry.Doc.Dex) is { Deleted: false } dex
        ? FullDex.Decide(entry.DexHash, entry.Doc.DexHash, dex.Doc.Hash) : null;

    public DexSave? DexOf(SaveEntry entry) => _dex.GetValueOrDefault(entry.Doc.Dex) is { Deleted: false } dex ? dex : null;

    /// <summary>Junta os dois lados. <paramref name="send"/> grava na nuvem só se nada mudou lá desde a data informada.</summary>
    public async Task MeetDexAsync(Func<Rec, long?, Task<bool>> send)
    {
        foreach (var dex in DexSaves.ToList())
        {
            if (EntryOf(dex) is not { } entry) await AdoptAsync(dex, DexId(dex.Name), false);
            else await StepAsync(entry, dex, send);
        }
        // Saves que a pessoa mandou para o FullDex e que ainda não estão lá.
        foreach (var entry in _saves.Values.Where(e => e.Doc.Dex.Length > 0 && e.Doc.DexHash.Length == 0 && DexOf(e) is null).ToList())
            await SendAsync(entry, _dex.GetValueOrDefault(entry.Doc.Dex), send);
    }

    private async Task StepAsync(SaveEntry entry, DexSave dex, Func<Rec, long?, Task<bool>> send)
    {
        switch (FullDex.Decide(entry.DexHash, entry.Doc.DexHash, dex.Doc.Hash))
        {
            case DexStep.Same when entry.Doc.DexHash != dex.Doc.Hash: await AgreeAsync(entry, dex.Doc.Hash); break;
            case DexStep.Pull: await TakeAsync(entry, dex, "Antes da versão do FullDex"); break;
            case DexStep.Push: await SendAsync(entry, dex, send); break;
        }
    }

    private Task AgreeAsync(SaveEntry entry, string hash)
    {
        entry.Doc.DexHash = hash;
        return PutAsync(Rec.Of("save:" + entry.Id, entry.Doc));
    }

    private static SaveSession? OpenDex(DexSave dex)
    {
        if (dex.Refusal is not null) return null;
        var session = SaveSession.Open(dex.Doc.Bytes, dex.Name, out var error);
        dex.Refusal = session is null ? error : null;
        return session;
    }

    private async Task TakeAsync(SaveEntry entry, DexSave dex, string reason)
    {
        if (OpenDex(dex) is not { } session) return;
        var was = entry.Doc;
        await store.BackupAsync(entry.Id, reason, was.Bytes);
        if (entry.Doc != was) return; // editado enquanto isso: a próxima sincronização decide
        var doc = Describe(session, was.Name, was.FileName, dex.Doc.Bytes, was);
        doc.DexHash = dex.Doc.Hash;
        await PutAsync(Rec.Of("save:" + entry.Id, doc));
        entry.BackedUp = false;
    }

    private async Task SendAsync(SaveEntry entry, DexSave? dex, Func<Rec, long?, Task<bool>> send)
    {
        var doc = new DexDoc { Hash = entry.DexHash, Device = "PokeBank", SavedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds(), Bytes = entry.DexBytes };
        var rec = Rec.Of("fulldex:" + entry.Doc.Dex, doc);
        rec.UpdatedAt = Math.Max(rec.UpdatedAt, (dex?.UpdatedAt ?? 0) + 1);
        rec.Dirty = false;
        if (!await send(rec, dex?.UpdatedAt)) return; // o FullDex gravou agora há pouco: fica para a próxima
        await store.PutAsync([rec]);
        Apply(rec);
        await AgreeAsync(entry, doc.Hash);
    }

    /// <summary>Traz um save que só existe no FullDex, ou liga ao que já está aqui, do mesmo jogo e treinador.</summary>
    private async Task AdoptAsync(DexSave dex, string id, bool asked)
    {
        if (!asked && (await store.AllAsync()).Any(r => r.Key == "save:" + id)) return; // a pessoa removeu ou desligou
        if (OpenDex(dex) is not { } session) return;
        if (Twin(session) is { Doc.Dex.Length: 0 } twin)
        {
            // Nunca foram comparados: se forem diferentes, a pessoa escolhe.
            twin.Doc.Dex = dex.Name;
            await AgreeAsync(twin, twin.DexHash == dex.Doc.Hash ? dex.Doc.Hash : "");
            return;
        }
        var doc = Describe(session, Names.Game(session.Save), dex.Name, dex.Doc.Bytes, null);
        (doc.Dex, doc.DexHash) = (dex.Name, dex.Doc.Hash);
        await PutAsync(Rec.Of("save:" + id, doc));
        await store.BackupAsync(id, "Primeira versão do FullDex", dex.Doc.Bytes);
    }

    /// <summary>Volta a mostrar um save do FullDex que foi removido do PokeBank.</summary>
    public Task BringDexAsync(DexSave dex) => AdoptAsync(dex, Guid.NewGuid().ToString("N"), true);

    /// <summary>Resolve um save que mudou nos dois lados. O que não ficar vai para os backups.</summary>
    public async Task SettleDexAsync(SaveEntry entry, bool keepFullDex)
    {
        if (DexOf(entry) is not { } dex) return;
        if (keepFullDex)
        {
            await TakeAsync(entry, dex, "Versão do PokeBank");
            if (dex.Refusal is { } why) throw new InvalidOperationException(why);
            return;
        }
        await store.BackupAsync(entry.Id, "Versão do FullDex", dex.Doc.Bytes);
        await AgreeAsync(entry, dex.Doc.Hash); // daqui em diante só este lado mudou, e ele sobe
    }

    /// <summary>Liga este save ao FullDex com este nome de arquivo.</summary>
    public Task LinkDexAsync(SaveEntry entry, string name)
    {
        name = name.Trim();
        if (!name.EndsWith(".sav", StringComparison.OrdinalIgnoreCase) || name.Length is < 5 or > 150 || name.Any(c => char.IsControl(c) || "\\/:*?\"<>|".Contains(c)))
            throw new InvalidOperationException("O nome precisa terminar em .sav, como platinum.sav.");
        if (_saves.Values.FirstOrDefault(s => s.Doc.Dex == name) is { } other) throw new InvalidOperationException($"{other.Doc.Name} já usa esse nome no FullDex.");
        entry.Doc.Dex = name;
        return AgreeAsync(entry, "");
    }

    public Task UnlinkDexAsync(SaveEntry entry)
    {
        var name = entry.Doc.Dex;
        entry.Doc.Dex = "";
        entry.Doc.DexHash = "";
        var rec = Rec.Of("save:" + entry.Id, entry.Doc);
        return entry.Id == DexId(name) ? PutAsync(rec) : PutAsync(rec, Rec.Gone("save:" + DexId(name)));
    }
}
