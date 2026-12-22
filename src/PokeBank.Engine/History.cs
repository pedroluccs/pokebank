using PKHeX.Core;

namespace PokeBank.Engine;

// Ideia do OpenHome (nada se perde ao voltar para gerações antigas); regras de restauração
// adaptadas de PokemonHistoryService.cs do PKForge (GPLv3).

/// <summary>
/// O que o PokeBank lembra de um Pokémon: os bytes exatos que ele tinha em cada formato que deixou
/// (<see cref="Left"/>) e como chegou em cada formato (<see cref="Landed"/>).
/// </summary>
public sealed class MonHistory
{
    public List<string> Souls { get; set; } = [];
    public Dictionary<string, string> Left { get; set; } = [];
    public Dictionary<string, string> Landed { get; set; } = [];
    public List<string> Games { get; set; } = [];

    /// <summary>Identidade estável. Gen 1-2 não têm PID e ficam de fora.</summary>
    public static string? SoulOf(PKM pk) => pk is { Species: > 0, IsEgg: false, Format: >= 3 }
        ? $"{(pk.Format >= 6 ? pk.EncryptionConstant : pk.PID):X8}:{pk.TID16}:{pk.OriginalTrainerName}"
        : null;

    /// <summary>Registra uma viagem entre formatos.</summary>
    public void Record(PKM from, PKM landed, string toGame)
    {
        foreach (var soul in new[] { SoulOf(from), SoulOf(landed) })
            if (soul is not null && !Souls.Contains(soul)) Souls.Add(soul);
        Left[MonBytes.FormatOf(from)] = Convert.ToBase64String(MonBytes.Write(from));
        Landed[MonBytes.FormatOf(landed)] = Convert.ToBase64String(MonBytes.Write(landed));
        if (Games.LastOrDefault() != toGame) Games.Add(toGame);
    }

    internal PKM? Copy(Dictionary<string, string> of, PKM like) =>
        of.TryGetValue(MonBytes.FormatOf(like), out var data)
        && MonBytes.Read(Convert.FromBase64String(data), MonBytes.FormatOf(like)) is { } pk && pk.GetType() == like.GetType() ? pk : null;
}

public sealed record TransferPlan(PKM Source, PKM Result, bool Backwards, bool Restored, IReadOnlyList<string> Notes, bool Legal);

public static class Transfer
{
    /// <summary>
    /// Prepara a ida de <paramref name="source"/> para o save, sem escrever nada. Se ele já esteve
    /// nesse formato, parte dos dados originais e aplica só o que mudou desde então.
    /// </summary>
    public static TransferPlan? Plan(PKM source, SaveFile target, MonHistory? history, out string? refusal)
    {
        var conversion = CrossFormatConverter.Convert(source, target, out refusal);
        if (conversion is null) return null;
        var plain = conversion.Entity;
        IReadOnlyList<string> notes = conversion.Warnings;
        var restored = false;
        if (history is not null && source.GetType() != plain.GetType()
            && history.Copy(history.Left, plain) is { } old && SameMon(old, plain))
        {
            plain = Restore(old, plain, source, history.Copy(history.Landed, source), target, out var kept);
            notes = kept;
            restored = true;
        }
        plain.ResetPartyStats();
        plain.RefreshChecksum();
        return new(source, plain, conversion.Backwards && !restored, restored, notes, Legality.IsLegal(plain));
    }

    private static bool SameMon(PKM old, PKM plain)
    {
        var tree = EvolutionTree.GetEvolutionTree(plain.Context);
        if (tree.GetBaseSpeciesForm(old.Species, old.Form).Item1 != tree.GetBaseSpeciesForm(plain.Species, plain.Form).Item1) return false;
        Span<int> a = stackalloc int[6], b = stackalloc int[6];
        old.GetIVs(a);
        plain.GetIVs(b);
        return a.SequenceEqual(b);
    }

    private static PKM Restore(PKM old, PKM plain, PKM now, PKM? baseline, SaveFile target, out IReadOnlyList<string> notes)
    {
        var back = old.Clone();
        var kept = new List<string>();

        var evolved = baseline is null ? plain.Species != old.Species : now.Species != baseline.Species || now.Form != baseline.Form;
        if (evolved && (plain.Species != old.Species || plain.Form != old.Form))
        {
            var slot = old.AbilityNumber switch { 4 => 2, 2 => 1, _ => 0 };
            (back.Species, back.Form) = (plain.Species, plain.Form);
            back.RefreshAbility(slot);
            if (!back.IsNicknamed) back.ClearNickname();
            kept.Add($"evolução para {Names.Species(plain.Species)}");
        }
        if (plain.CurrentLevel > back.CurrentLevel)
        {
            back.CurrentLevel = plain.CurrentLevel;
            kept.Add($"nível {plain.CurrentLevel}");
        }
        if (plain.CurrentLevel == back.CurrentLevel && plain.EXP > back.EXP) back.EXP = plain.EXP;

        var newMoves = baseline is not null && !Moves(now).SequenceEqual(Moves(baseline)) && plain.Move1 != 0;
        if (newMoves)
        {
            CopyMoves(back, plain);
            kept.Add("golpes novos");
        }
        if (baseline is not null && !Evs(now).SequenceEqual(Evs(baseline)))
        {
            back.SetEVs(Evs(plain));
            kept.Add("EVs");
        }
        if (baseline is not null && now.Nickname != baseline.Nickname)
        {
            back.IsNicknamed = plain.IsNicknamed;
            back.Nickname = plain.Nickname;
            if (!back.IsNicknamed) back.ClearNickname();
            kept.Add("apelido");
        }
        if (back.HeldItem != plain.HeldItem)
        {
            back.HeldItem = plain.HeldItem; // o item antigo ficou no outro jogo: não duplicar
            kept.Add("item atual");
        }
        var ribbons = GainRibbons(back, plain);
        if (ribbons > 0) kept.Add($"{ribbons} fita(s) nova(s)");

        CrossFormatConverter.ReceivedBy(back, target);
        back.HealPP();
        back.RefreshChecksum();

        // Um golpe aprendido lá pode não ser legal aqui: nesse caso voltam os antigos.
        if (newMoves && !Legality.IsLegal(back) && Legality.IsLegal(old))
        {
            var before = back.Clone();
            CopyMoves(before, old);
            before.HealPP();
            before.RefreshChecksum();
            if (Legality.IsLegal(before))
            {
                back = before;
                kept.Remove("golpes novos");
            }
        }
        var lines = new List<string> { "Dados originais deste formato recuperados do histórico." };
        if (kept.Count > 0) lines.Add("Mantido do outro jogo: " + string.Join(", ", kept) + ".");
        notes = lines;
        return back;
    }

    private static int GainRibbons(PKM into, PKM from)
    {
        var gained = 0;
        var mine = RibbonInfo.GetRibbonInfo(into).ToDictionary(r => r.Name);
        foreach (var r in RibbonInfo.GetRibbonInfo(from))
        {
            if (!mine.TryGetValue(r.Name, out var have) || r.Type != have.Type) continue;
            if (r.Type == RibbonValueType.Boolean ? r.HasRibbon && !have.HasRibbon : r.RibbonCount > have.RibbonCount)
                if (ReflectUtil.SetValue(into, r.Name, r.Type == RibbonValueType.Boolean ? true : r.RibbonCount)) gained++;
        }
        return gained;
    }

    private static void CopyMoves(PKM into, PKM from)
    {
        into.SetMoves(Moves(from));
        (into.Move1_PPUps, into.Move2_PPUps, into.Move3_PPUps, into.Move4_PPUps) =
            (from.Move1_PPUps, from.Move2_PPUps, from.Move3_PPUps, from.Move4_PPUps);
    }

    private static ushort[] Moves(PKM pk) => [pk.Move1, pk.Move2, pk.Move3, pk.Move4];

    private static int[] Evs(PKM pk)
    {
        var evs = new int[6];
        pk.GetEVs(evs);
        return evs;
    }
}
