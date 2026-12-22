using System.Buffers.Binary;
using System.IO.Compression;
using PKHeX.Core;

namespace PokeBank.Engine;

/// <summary>Uma posição no save. <see cref="Box"/> -1 é a equipe.</summary>
public readonly record struct SlotRef(int Box, int Slot)
{
    public const int Party = -1;
    public bool IsParty => Box == Party;
}

/// <summary>Um save aberto. Toda escrita é cirúrgica: não mexe na Pokédex nem em recordes sem pedir.</summary>
public sealed class SaveSession
{
    // O padrão do PKHeX também marca a Pokédex, soma recordes e troca o treinador atual.
    private static readonly EntityImportSettings Surgical = EntityImportSettings.FromFlags(EntityImportFlags.Checksum);
    private static readonly EntityImportSettings Received = EntityImportSettings.FromFlags(EntityImportFlags.Checksum | EntityImportFlags.Dex);

    public SaveFile Save { get; }

    private readonly Wrapper _wrapper;

    private SaveSession(SaveFile save, Wrapper? wrapper = null) => (Save, _wrapper) = (save, wrapper ?? Wrapper.None);

    /// <summary>Save de cartucho de DS (Diamond até White 2), que os emuladores guardam em formatos diferentes.</summary>
    public bool IsDS => Save is SAV4 or SAV5;

    /// <summary>Abre um save, ou devolve null com o motivo em <paramref name="error"/>.</summary>
    public static SaveSession? Open(byte[] file, string? fileName, out string error)
    {
        error = "Este arquivo não é um save de Pokémon que eu reconheça.";
        try
        {
            if (DeSmuMe.IsState(file))
            {
                error = "Isto é um save state do DeSmuME, não o save do jogo. Salve pelo menu do próprio jogo e abra o arquivo .dsv.";
                return null;
            }
            var (raw, wrapper) = Wrapper.Open(Unzip(file));
            if (Parse(raw, fileName) is not { } sav) return null;
            error = Unsafe(sav, raw, fileName) ?? "";
            return error == "" ? new SaveSession(sav, wrapper) : null;
        }
        catch (Exception e) when (e is KeyNotFoundException or ArgumentException or IndexOutOfRangeException or InvalidDataException or InvalidOperationException)
        {
            error = "O save parece danificado ou incompleto. Extraia de novo e tente outra vez.";
            return null;
        }
    }

    // O leitor do PKHeX altera o buffer que recebe, então cada leitura tem a própria cópia.
    private static SaveFile? Parse(byte[] raw, string? fileName) =>
        SaveUtil.TryGetSaveFile(raw.ToArray(), out var sav, fileName ?? "") ? sav : null;

    /// <summary>
    /// Por que gravar neste save seria arriscado, ou null. ROM hacks de GBA (Radical Red, Unbound) têm o
    /// tamanho de um save oficial, e o PKHeX os abre como se fossem: gravar destruiria o progresso.
    /// </summary>
    private static string? Unsafe(SaveFile sav, byte[] raw, string? fileName)
    {
        const string hack = "Este save é de uma ROM hack com formato próprio (ou está corrompido). Editar estragaria o progresso, então não abro.";
        var mons = new SaveSession(sav).All().Select(m => m.Mon).ToList();
        if (mons.Count > 0 && mons.Count(m => !m.ChecksumValid) * 2 > mons.Count) return hack;

        var written = Parse(raw, fileName)!.Write().ToArray();
        if (sav is SAV3 && raw.Length >= 0x1C000 && written.Length == raw.Length)
        {
            // Checksum dos setores principais. Os 4 extras, no fim, variam até em saves oficiais.
            for (var sector = 0; sector < 28; sector++)
                if (!raw.AsSpan(sector * 0x1000 + 0xFF6, 2).SequenceEqual(written.AsSpan(sector * 0x1000 + 0xFF6, 2))) return hack;
        }
        // Áreas não usadas podem mudar na primeira gravação; os Pokémon não, e a segunda tem que sair idêntica.
        if (Parse(written, fileName) is not { } again
            || !new SaveSession(again).All().Select(m => m.Mon).SequenceEqual(mons, SameMon)
            || !again.Write().Span.SequenceEqual(written))
            return "Não consegui regravar este save sem alterações, então não abro para não arriscar seus dados.";
        return null;
    }

    private static readonly IEqualityComparer<PKM> SameMon =
        EqualityComparer<PKM>.Create((a, b) => a!.Data.SequenceEqual(b!.Data), pk => pk.Species);

    public static SaveSession Blank(GameVersion version, string trainer = "Trainer") => new(BlankSaveFile.Get(version, trainer));

    /// <summary>O arquivo no mesmo formato em que chegou.</summary>
    public byte[] Write() => _wrapper.Wrap(Save.Write().ToArray());

    /// <summary>O save puro, sem o rodapé do DeSmuME: melonDS, flashcards e consoles.</summary>
    public byte[] WriteRaw() => Save.Write().ToArray();

    /// <summary>O .dsv que o DeSmuME do PC e o Manic EMU leem. Só para <see cref="IsDS"/>.</summary>
    public byte[] WriteDsv()
    {
        if (_wrapper.Footer.Length > 0) return Write();
        var raw = WriteRaw();
        return [.. raw, .. DeSmuMe.Footer(raw.Length)];
    }

    /// <summary>Conteúdo para gravar num arquivo com este nome. Um .dsv sem rodapé seria apagado pelo DeSmuME.</summary>
    public byte[] WriteFor(string fileName) =>
        IsDS && fileName.EndsWith(".dsv", StringComparison.OrdinalIgnoreCase) ? WriteDsv() : Write();

    /// <summary>Regras de legalidade que dependem do save aberto (era Game Boy, Virtual Console).</summary>
    public void Activate() => ParseSettings.InitFromSaveFileData(Save);

    public PKM Get(SlotRef at) => at.IsParty
        ? at.Slot < Save.PartyCount ? Save.GetPartySlotAtIndex(at.Slot) : Save.BlankPKM
        : Save.GetBoxSlotAtIndex(at.Box, at.Slot);

    public bool IsLocked(SlotRef at) => !at.IsParty && Save.IsBoxSlotOverwriteProtected(at.Box, at.Slot);

    /// <summary>Grava uma edição no lugar.</summary>
    public void Set(SlotRef at, PKM pk) => Put(at, pk, Surgical);

    /// <summary>Grava um Pokémon que chegou de fora: também registra na Pokédex, como o jogo faz.</summary>
    public void Receive(SlotRef at, PKM pk) => Put(at, pk, Received);

    private void Put(SlotRef at, PKM pk, EntityImportSettings how)
    {
        if (pk.GetType() != Save.PKMType) throw new ArgumentException($"{pk.GetType().Name} não cabe neste save ({Save.PKMType.Name}).");
        if (IsLocked(at)) throw new InvalidOperationException("Esta posição está travada pelo jogo (equipe de batalha).");
        pk.RefreshChecksum();
        if (at.IsParty)
        {
            pk.ResetPartyStats();
            Save.SetPartySlotAtIndex(pk, Math.Min(at.Slot, Save.PartyCount), how);
        }
        else Save.SetBoxSlotAtIndex(pk, at.Box, at.Slot, how);
    }

    public void Clear(SlotRef at)
    {
        if (IsLocked(at)) throw new InvalidOperationException("Esta posição está travada pelo jogo (equipe de batalha).");
        if (at.IsParty)
        {
            if (Save.PartyCount <= 1) throw new InvalidOperationException("A equipe precisa ter pelo menos 1 Pokémon.");
            var party = Save.PartyData.ToList();
            if (at.Slot >= party.Count) return;
            party.RemoveAt(at.Slot);
            WriteParty(party);
        }
        else Save.SetBoxSlotAtIndex(Save.BlankPKM, at.Box, at.Slot, Surgical);
    }

    /// <summary>Move ou troca de lugar. A equipe fica sempre compacta, como nos jogos.</summary>
    public void Move(SlotRef from, SlotRef to)
    {
        if (from == to) return;
        var moving = Get(from).Clone();
        if (moving.Species == 0) return;
        if (IsLocked(from) || IsLocked(to)) throw new InvalidOperationException("Esta posição está travada pelo jogo (equipe de batalha).");

        if (from.IsParty && to.IsParty)
        {
            var party = Save.PartyData.ToList();
            if (to.Slot < party.Count) (party[from.Slot], party[to.Slot]) = (party[to.Slot], party[from.Slot]);
            else { party.RemoveAt(from.Slot); party.Add(moving); }
            WriteParty(party);
            return;
        }

        var displaced = Get(to).Clone();
        if (displaced.Species == 0)
        {
            Clear(from); // recusa antes de escrever se a equipe ficaria vazia
            Set(to, moving);
            return;
        }
        Set(to, moving);
        Set(from, displaced);
    }

    private void WriteParty(List<PKM> party)
    {
        for (var i = 0; i < party.Count; i++) Save.SetPartySlotAtIndex(party[i], i, Surgical);
        for (var i = Save.PartyCount - 1; i >= party.Count; i--) Save.DeletePartySlot(i);
    }

    public SlotRef? FirstEmpty(int startBox = 0)
    {
        for (var n = 0; n < Save.BoxCount; n++)
        {
            var box = (startBox + n) % Save.BoxCount;
            for (var slot = 0; slot < Save.BoxSlotCount; slot++)
            {
                var at = new SlotRef(box, slot);
                if (!IsLocked(at) && Get(at).Species == 0) return at;
            }
        }
        return null;
    }

    public IEnumerable<(SlotRef At, PKM Mon)> All()
    {
        for (var i = 0; i < Save.PartyCount; i++)
            if (Save.GetPartySlotAtIndex(i) is { Species: > 0 } pk) yield return (new(SlotRef.Party, i), pk);
        if (!Save.HasBox) yield break;
        for (var box = 0; box < Save.BoxCount; box++)
        for (var slot = 0; slot < Save.BoxSlotCount; slot++)
            if (Save.GetBoxSlotAtIndex(box, slot) is { Species: > 0 } pk) yield return (new(box, slot), pk);
    }

    public string BoxName(int box) =>
        Save is IBoxDetailNameRead named && named.GetBoxName(box) is { Length: > 0 } name ? name : $"Box {box + 1}";

    /// <summary>Ordena uma box pela Pokédex. Posições travadas ficam onde estão.</summary>
    public void SortBox(int box)
    {
        var free = Enumerable.Range(0, Save.BoxSlotCount).Select(s => new SlotRef(box, s)).Where(s => !IsLocked(s)).ToList();
        var mons = free.Select(s => Get(s).Clone()).Where(p => p.Species > 0)
            .OrderBy(p => p.Species).ThenBy(p => p.Form).ThenByDescending(p => p.CurrentLevel).ToList();
        for (var i = 0; i < free.Count; i++)
            if (i < mons.Count) Set(free[i], mons[i]); else Clear(free[i]);
    }

    /// <summary>O RetroArch pode compactar o save (RZIP). Ele também aceita o arquivo sem compressão de volta.</summary>
    private static byte[] Unzip(byte[] file)
    {
        if (file.Length < 24 || !file.AsSpan(0, 8).SequenceEqual("#RZIPv1#"u8)) return file;
        var total = BinaryPrimitives.ReadUInt64LittleEndian(file.AsSpan(12));
        if (total > 16 * 1024 * 1024) return file;
        using var output = new MemoryStream((int)total);
        for (var at = 20; at + 4 <= file.Length;)
        {
            var size = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(at));
            at += 4;
            if (size < 0 || at + size > file.Length) return file;
            using var zlib = new ZLibStream(new MemoryStream(file, at, size), CompressionMode.Decompress);
            zlib.CopyTo(output);
            at += size;
        }
        return output.Length == (long)total ? output.ToArray() : file;
    }
}
