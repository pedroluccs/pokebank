using PKHeX.Core;
using PokeBank.Engine;

namespace PokeBank.UI.Data;

public sealed class SaveEntry(string id, SaveDoc doc)
{
    private string? _hash;
    public string Id { get; } = id;
    public SaveDoc Doc { get; set { field = value; _hash = null; } } = doc;
    /// <summary>O que iria para o FullDex: o save puro, sem o rodapé do DeSmuME.</summary>
    public byte[] DexBytes => DeSmuMe.HasFooter(Doc.Bytes) && SaveSession.Open(Doc.Bytes, Doc.FileName, out _) is { } s ? s.WriteRaw() : Doc.Bytes;
    public string DexHash => _hash ??= FullDex.Hash(DexBytes);
    public SaveSession? Session { get; set; }
    public bool BackedUp { get; set; }
    public GameVersion Version => (GameVersion)Doc.Version;
}

public sealed record BankMon(string Id, string Box, int Slot, string From, PKM Mon);
public sealed record BankBox(string Id, string Name, long Order);

/// <summary>De onde um Pokémon sai ou para onde vai: uma posição de um save ou do banco.</summary>
public sealed record Place(string? SaveId, SlotRef At, string? BoxId)
{
    public static Place InSave(string saveId, SlotRef at) => new(saveId, at, null);
    public static Place InBank(string boxId, int slot) => new(null, new(0, slot), boxId);
    public bool IsBank => BoxId is not null;
}

/// <summary>
/// Tudo o que o app guarda. Cada operação grava todas as suas partes numa única transação, para um
/// Pokémon nunca sumir nem duplicar se o navegador fechar no meio.
/// </summary>
public sealed partial class Library(BrowserStore store)
{
    public const int BankSlots = 30;
    private readonly Dictionary<string, SaveEntry> _saves = [];
    private readonly Dictionary<string, BankMon> _mons = [];
    private readonly Dictionary<string, BankBox> _boxes = [];
    private readonly Dictionary<string, MonHistory> _history = [];
    private Task? _loading;

    public event Action? Changed;
    /// <summary>Há mudanças locais para enviar.</summary>
    public event Action? Dirtied;

    public bool Loaded { get; private set; }
    public IEnumerable<SaveEntry> Saves => _saves.Values.OrderByDescending(s => s.Doc.Generation).ThenBy(s => s.Doc.Name);
    public IEnumerable<BankBox> Boxes => _boxes.Values.OrderBy(b => b.Order);
    public IReadOnlyCollection<BankMon> Mons => _mons.Values;

    public SaveEntry? Save(string id) => _saves.GetValueOrDefault(id);
    public BankMon? MonAt(string box, int slot) => _mons.Values.FirstOrDefault(m => m.Box == box && m.Slot == slot);

    public Task LoadAsync() => _loading ??= LoadCore();

    private async Task LoadCore()
    {
        foreach (var rec in await store.AllAsync()) Apply(rec);
        if (_boxes.Count == 0) await PutAsync(Rec.Of("box:first", new BoxDoc { Name = "Box 1", Order = 1 })); // id fixo: dois aparelhos novos não criam duas
        Loaded = true;
        Changed?.Invoke();
    }

    /// <summary>Aplica uma linha na memória. Usado ao carregar, ao gravar e ao receber da nuvem.</summary>
    private void Apply(Rec rec)
    {
        var (kind, id) = (rec.Key[..rec.Key.IndexOf(':')], rec.Key[(rec.Key.IndexOf(':') + 1)..]);
        switch (kind)
        {
            case "save" when rec.Deleted: _saves.Remove(id); break;
            case "save":
                var doc = rec.Read<SaveDoc>();
                if (!_saves.TryGetValue(id, out var entry)) _saves[id] = new SaveEntry(id, doc);
                else
                {
                    if (!entry.Doc.Bytes.AsSpan().SequenceEqual(doc.Bytes)) entry.Session = null;
                    entry.Doc = doc;
                }
                break;
            case "mon" when rec.Deleted: _mons.Remove(id); break;
            case "mon":
                var mon = rec.Read<MonDoc>();
                if (MonBytes.Read(mon.Bytes, mon.Format) is { } pk) _mons[id] = new(id, mon.Box, mon.Slot, mon.From, pk);
                break;
            case "box" when rec.Deleted: _boxes.Remove(id); break;
            case "box":
                var box = rec.Read<BoxDoc>();
                _boxes[id] = new(id, box.Name, box.Order);
                break;
            case "fulldex": _dex[id] = new(id, rec); break;
            case "key" when id == "fulldex": DexKey = rec.Deleted ? "" : rec.Read<DexKey>().Key; break;
            case "history" when !rec.Deleted: _history[id] = rec.Read<MonHistory>(); break;
        }
    }

    private Task PutAsync(params Rec[] recs) => PutAsync(recs, null);

    private async Task PutAsync(Rec[] recs, Action? then)
    {
        await store.PutAsync(recs);
        foreach (var rec in recs) Apply(rec);
        then?.Invoke();
        Changed?.Invoke();
        Dirtied?.Invoke();
    }

    /// <summary>Recebe linhas mais novas da nuvem.</summary>
    public async Task ReceiveAsync(IReadOnlyList<Rec> recs)
    {
        if (recs.Count == 0) return;
        await store.PutAsync(recs);
        foreach (var rec in recs) Apply(rec);
        Resolve();
        Changed?.Invoke();
    }

    /// <summary>Dois aparelhos podem ter usado a mesma posição do banco offline: o segundo vai para um espaço livre.</summary>
    private void Resolve()
    {
        foreach (var clash in _mons.Values.GroupBy(m => (m.Box, m.Slot)).Where(g => g.Count() > 1).ToList())
        foreach (var extra in clash.OrderBy(m => m.Id).Skip(1).ToList())
        {
            var (box, slot) = FreeBankSlot() ?? ("first", -1);
            _mons[extra.Id] = extra with { Box = box, Slot = slot };
        }
        foreach (var lost in _mons.Values.Where(m => !_boxes.ContainsKey(m.Box) || m.Slot < 0).ToList())
            if (FreeBankSlot() is { } free) _mons[lost.Id] = lost with { Box = free.Box, Slot = free.Slot };
    }

    // ── Saves ──

    public SaveSession Open(SaveEntry entry)
    {
        if (entry.Session is null)
        {
            entry.Session = SaveSession.Open(entry.Doc.Bytes, entry.Doc.FileName, out var error) ?? throw new InvalidOperationException(error);
        }
        entry.Session.Activate();
        return entry.Session;
    }

    /// <summary>O save já guardado que é do mesmo jogo e treinador deste, se houver.</summary>
    public SaveEntry? Twin(SaveSession s) => _saves.Values.FirstOrDefault(e =>
        e.Doc.Version == (int)s.Save.Version && e.Doc.Trainer == s.Save.OT && e.Doc.TrainerId == TrainerId(s.Save));

    public async Task<SaveEntry> ImportAsync(SaveSession session, byte[] bytes, string fileName, SaveEntry? replace)
    {
        var id = replace?.Id ?? Guid.NewGuid().ToString("N");
        if (replace is not null) await store.BackupAsync(id, "Antes de atualizar", replace.Doc.Bytes);
        var doc = Describe(session, replace?.Doc.Name ?? Names.Game(session.Save), fileName, bytes, replace?.Doc);
        await PutAsync(Rec.Of("save:" + id, doc));
        await store.BackupAsync(id, "Original importado", bytes);
        _saves[id].Session = null;
        return _saves[id];
    }

    private static string TrainerId(SaveFile sav) => sav.DisplayTID.ToString(sav.Generation >= 7 ? "D6" : "D5");

    private static SaveDoc Describe(SaveSession s, string name, string fileName, byte[] bytes, SaveDoc? was)
    {
        var mons = s.All().Select(m => m.Mon).Where(m => !m.IsEgg).ToList();
        return new SaveDoc
        {
            Name = name, FileName = fileName, Bytes = bytes, Dex = was?.Dex ?? "", DexHash = was?.DexHash ?? "",
            Version = (int)s.Save.Version, Generation = s.Save.Generation,
            Trainer = s.Save.OT, TrainerId = TrainerId(s.Save), PlayTime = s.Save.PlayTimeString,
            Count = mons.Count,
            Owned = [.. mons.GroupBy(m => m.Species).Select(g => g.Any(m => m.IsShiny) ? -g.Key : g.Key)],
        };
    }

    /// <summary>Muda um save e grava, junto com <paramref name="change"/> no banco. Se algo falhar, nada muda.</summary>
    public Task ChangeAsync(SaveEntry entry, Func<SaveSession, IEnumerable<Rec>?> change) =>
        ChangeAsync([entry], () => change(Open(entry)));

    private async Task ChangeAsync(SaveEntry[] entries, Func<IEnumerable<Rec>?> change)
    {
        foreach (var entry in entries.Where(e => !e.BackedUp))
        {
            await store.BackupAsync(entry.Id, "Antes de editar", entry.Doc.Bytes);
            entry.BackedUp = true;
        }
        try
        {
            var recs = change()?.ToList() ?? [];
            var sessions = entries.Select(e => e.Session).ToList();
            recs.AddRange(entries.Select(e => Rec.Of("save:" + e.Id, Describe(e.Session!, e.Doc.Name, e.Doc.FileName, e.Session!.Write(), e.Doc))));
            await PutAsync([.. recs], () => { for (var i = 0; i < entries.Length; i++) entries[i].Session = sessions[i]; });
        }
        catch
        {
            foreach (var entry in entries) entry.Session = null; // relê do que está gravado
            throw;
        }
    }

    public Task RenameSaveAsync(SaveEntry entry, string name)
    {
        entry.Doc.Name = name;
        return PutAsync(Rec.Of("save:" + entry.Id, entry.Doc));
    }

    /// <summary>Tira o save daqui. O do FullDex continua na nuvem dele e só volta se a pessoa pedir.</summary>
    public Task DeleteSaveAsync(SaveEntry entry) => entry.Doc.Dex.Length == 0
        ? PutAsync(Rec.Gone("save:" + entry.Id))
        : PutAsync(Rec.Gone("save:" + entry.Id), Rec.Gone("save:" + DexId(entry.Doc.Dex)));

    public async Task RestoreAsync(SaveEntry entry, byte[] bytes)
    {
        var session = SaveSession.Open(bytes, entry.Doc.FileName, out var error) ?? throw new InvalidOperationException(error);
        await store.BackupAsync(entry.Id, "Antes de restaurar", entry.Doc.Bytes);
        await PutAsync(Rec.Of("save:" + entry.Id, Describe(session, entry.Doc.Name, entry.Doc.FileName, bytes, entry.Doc)));
    }

    // ── Banco ──

    public Task AddBoxAsync() => PutAsync(Rec.Of("box:" + Guid.NewGuid().ToString("N"), new BoxDoc { Name = $"Box {_boxes.Count + 1}", Order = Rec.Now }));

    public Task RenameBoxAsync(BankBox box, string name) => PutAsync(Rec.Of("box:" + box.Id, new BoxDoc { Name = name, Order = box.Order }));

    public Task DeleteBoxAsync(BankBox box) => _mons.Values.Any(m => m.Box == box.Id)
        ? throw new InvalidOperationException("Esvazie a box antes de apagar.")
        : PutAsync(Rec.Gone("box:" + box.Id));

    public (string Box, int Slot)? FreeBankSlot(string? preferBox = null)
    {
        var used = _mons.Values.Select(m => (m.Box, m.Slot)).ToHashSet();
        foreach (var box in Boxes.OrderByDescending(b => b.Id == preferBox))
            for (var slot = 0; slot < BankSlots; slot++)
                if (!used.Contains((box.Id, slot))) return (box.Id, slot);
        return null;
    }

    private static Rec MonRec(string id, string box, int slot, string from, PKM pk) => Rec.Of("mon:" + id,
        new MonDoc { Box = box, Slot = slot, From = from, Format = MonBytes.FormatOf(pk), Bytes = MonBytes.Write(pk) });

    public Task AddToBankAsync(PKM pk, string from)
    {
        var free = FreeBankSlot() ?? throw new InvalidOperationException("O banco está cheio. Crie outra box.");
        return PutAsync(MonRec(Guid.NewGuid().ToString("N"), free.Box, free.Slot, from, pk));
    }

    public PKM? Peek(Place p) => p.IsBank
        ? MonAt(p.BoxId!, p.At.Slot)?.Mon
        : Save(p.SaveId!) is { } e && Open(e).Get(p.At) is { Species: > 0 } pk ? pk : null;

    /// <summary>Grava uma edição no lugar onde o Pokémon está.</summary>
    public Task EditAsync(Place p, PKM pk)
    {
        if (!p.IsBank) return ChangeAsync(Save(p.SaveId!)!, s => { s.Set(p.At, pk); return null; });
        var mon = MonAt(p.BoxId!, p.At.Slot)!;
        return PutAsync(MonRec(mon.Id, mon.Box, mon.Slot, mon.From, pk));
    }

    public Task ReleaseAsync(Place p) => p.IsBank
        ? PutAsync(Rec.Gone("mon:" + MonAt(p.BoxId!, p.At.Slot)!.Id))
        : ChangeAsync(Save(p.SaveId!)!, s => { s.Clear(p.At); return null; });

    // ── Movimento ──

    public MonHistory? HistoryOf(PKM pk) => MonHistory.SoulOf(pk) is { } soul
        ? _history.Values.FirstOrDefault(h => h.Souls.Contains(soul)) : null;

    /// <summary>O que acontece com o Pokémon se ele entrar neste save. Não grava nada.</summary>
    public TransferPlan? PlanInto(PKM pk, SaveEntry target, out string? refusal) =>
        Transfer.Plan(pk, Open(target).Save, HistoryOf(pk), out refusal);

    /// <summary>
    /// Move entre quaisquer dois lugares. <paramref name="plan"/> é obrigatório quando o destino é outro save.
    /// </summary>
    public async Task MoveAsync(Place from, Place to, TransferPlan? plan = null)
    {
        if (from == to) return;
        var occupied = Peek(to) is not null;

        if (from.IsBank && to.IsBank)
        {
            var a = MonAt(from.BoxId!, from.At.Slot)!;
            var recs = new List<Rec> { MonRec(a.Id, to.BoxId!, to.At.Slot, a.From, a.Mon) };
            if (MonAt(to.BoxId!, to.At.Slot) is { } b) recs.Add(MonRec(b.Id, a.Box, a.Slot, b.From, b.Mon));
            await PutAsync([.. recs]);
            return;
        }
        if (!from.IsBank && from.SaveId == to.SaveId)
        {
            await ChangeAsync(Save(from.SaveId!)!, s => { s.Move(from.At, to.At); return null; });
            return;
        }
        if (occupied) throw new InvalidOperationException("Já tem um Pokémon aí. Solte num espaço vazio.");

        if (to.IsBank)
        {
            var source = Save(from.SaveId!)!;
            await ChangeAsync(source, s =>
            {
                var pk = s.Get(from.At).Clone();
                s.Clear(from.At);
                return [MonRec(Guid.NewGuid().ToString("N"), to.BoxId!, to.At.Slot, source.Doc.Name, pk)];
            });
            return;
        }

        ArgumentNullException.ThrowIfNull(plan);
        var target = Save(to.SaveId!)!;
        SaveEntry[] touched = from.IsBank ? [target] : [Save(from.SaveId!)!, target];
        foreach (var entry in touched) Open(entry);
        await ChangeAsync(touched, () =>
        {
            var recs = new List<Rec>();
            if (from.IsBank) recs.Add(Rec.Gone("mon:" + MonAt(from.BoxId!, from.At.Slot)!.Id));
            else touched[0].Session!.Clear(from.At);
            target.Session!.Receive(to.At, plan.Result);
            if (plan.Source.GetType() != plan.Result.GetType() && MonHistory.SoulOf(plan.Source) is not null && MonHistory.SoulOf(plan.Result) is not null)
            {
                var known = HistoryOf(plan.Source);
                var id = known is null ? Guid.NewGuid().ToString("N") : _history.First(h => h.Value == known).Key;
                var history = known is null ? new MonHistory() : Rec.Of("", known).Read<MonHistory>(); // cópia: só vale se gravar
                history.Record(plan.Source, plan.Result, target.Doc.Name);
                recs.Add(Rec.Of("history:" + id, history));
            }
            return recs;
        });
    }

    // ── Pokédex ──

    /// <summary>Espécie → onde está, e se há um shiny.</summary>
    public Dictionary<int, (bool Shiny, List<string> Where)> Owned()
    {
        var all = new Dictionary<int, (bool Shiny, List<string> Where)>();
        void Add(int species, bool shiny, string where)
        {
            if (!all.TryGetValue(species, out var have)) have = (false, []);
            if (!have.Where.Contains(where)) have.Where.Add(where);
            all[species] = (have.Shiny || shiny, have.Where);
        }
        foreach (var save in _saves.Values)
            foreach (var s in save.Doc.Owned) Add(Math.Abs(s), s < 0, save.Doc.Name);
        foreach (var mon in _mons.Values.Where(m => !m.Mon.IsEgg)) Add(mon.Mon.Species, mon.Mon.IsShiny, "Banco");
        return all;
    }

    // ── Backup completo ──

    public async Task<string> ExportAllAsync() =>
        System.Text.Json.JsonSerializer.Serialize((await store.AllAsync()).Where(r => !r.Deleted && !IsDexOnly(r.Key)));

    /// <summary>Volta tudo ao estado do backup: o que não está nele é apagado.</summary>
    public async Task ImportAllAsync(string json)
    {
        var recs = System.Text.Json.JsonSerializer.Deserialize<List<Rec>>(json);
        if (recs is not { Count: > 0 } || recs.Any(r => !r.Key.Contains(':') || r.Data.Length == 0))
            throw new InvalidOperationException("Este arquivo não é um backup do PokeBank.");
        recs.RemoveAll(r => IsDexOnly(r.Key));
        foreach (var rec in recs.Where(r => r.Key.StartsWith("save:")))
        {
            // O save restaurado é mais velho que o do FullDex: a pessoa escolhe qual vale, em vez de um engolir o outro.
            var doc = rec.Read<SaveDoc>();
            if (doc.Dex.Length == 0) continue;
            doc.DexHash = "";
            rec.Data = System.Text.Json.JsonSerializer.Serialize(doc);
        }
        foreach (var rec in recs) (rec.UpdatedAt, rec.Dirty, rec.Deleted) = (Rec.Now, true, false);
        var keys = recs.Select(r => r.Key).ToHashSet();
        var gone = (await store.AllAsync()).Where(r => !r.Deleted && !keys.Contains(r.Key) && !IsDexOnly(r.Key)).Select(r => Rec.Gone(r.Key));
        await PutAsync([.. recs, .. gone]);
    }
}
