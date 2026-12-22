using PKHeX.Core;

namespace PokeBank.Engine;

/// <param name="Mon">Nulo quando não há versão legal.</param>
/// <param name="Recreated">O Pokémon veio de um encontro novo: local, data e PID mudaram.</param>
/// <param name="Notes">O que ficou diferente do conjunto pedido.</param>
public sealed record PerfectOutcome(PKM? Mon, bool Recreated, List<string> Notes);

/// <summary>Aplica um conjunto recomendado e só aceita resultado legal.</summary>
public static class Perfect
{
    /// <param name="others">Outros conjuntos da mesma espécie, para completar golpes que este jogo não tem.</param>
    /// <param name="level">Nível mínimo do resultado. Nunca baixa o nível.</param>
    public static PerfectOutcome Apply(SaveFile sav, PKM pk, Build build, IEnumerable<Build> others, byte level)
    {
        if (pk.IsEgg) return new(null, false, ["Ovos precisam nascer antes."]);
        var goal = Goal.From(pk, build, others, Math.Max(level, pk.CurrentLevel));

        (PKM Mon, bool New, List<string> Notes, int Lost)? best = null;
        bool Try(PKM? c, bool isNew)
        {
            if (c is null || c.Species != pk.Species || !Legality.IsLegal(c)) return false;
            var notes = goal.Missing(c);
            var lost = goal.LostIVs(c);
            if (best is not { } b || notes.Count < b.Notes.Count || (notes.Count == b.Notes.Count && lost < b.Lost)) best = (c, isNew, notes, lost);
            return notes.Count == 0;
        }

        // Primeiro no próprio Pokémon, que assim mantém origem, treinador e fitas.
        if (Try(goal.Stamp(pk, goal.Moves, Part.All), false) || Try(goal.Stamp(pk, goal.Moves, Part.All | Part.HyperTrain), false))
            return Done();

        // Natureza, habilidade ou IVs presos ao PID: só recriando.
        var tries = goal.Ideal.SequenceEqual(goal.Moves) ? new[] { goal.Moves } : [goal.Ideal, goal.Moves];
        foreach (var moves in tries)
        {
            var wanted = goal.Stamp(pk, moves, Part.All, forText: true);
            var nature = goal.Natures.Length > 0 ? goal.Natures[0] : (Nature?)null;
            if (Try(wanted is null ? null : Legality.Recreate(sav, wanted, pk, nature), true)) return Done();
        }

        // Lendários e outros sem ovo nos Gen 3 e 4: a natureza certa com os IVs mais altos que o jogo consegue gerar.
        if (goal.Stamp(pk, goal.Moves, Part.None) is { } basis && PidSearch(basis, goal) is { } found) Try(found, false);
        else if (best is { New: true } b && PidSearch(b.Mon, goal) is { } better) Try(better, true);

        // Sem versão completa: o melhor que der sem recriar.
        foreach (var part in new[] { Part.IVs | Part.Nature, Part.IVs | Part.Ability, Part.Nature | Part.Ability, Part.HyperTrain | Part.Ability, Part.HyperTrain, Part.IVs, Part.None })
            Try(goal.Stamp(pk, goal.Moves, part), false);
        return Done();

        PerfectOutcome Done() => best is { } b ? new(b.Mon, b.New, b.Notes) : new(null, false, ["Não encontrei uma versão legal deste Pokémon com esse conjunto."]);
    }

    /// <summary>
    /// Nos Gen 3 e 4 o mesmo sorteio define PID e IVs. Aqui o caminho é o inverso: parte dos IVs altos,
    /// acha o sorteio que os gera e fica com o melhor que tenha a natureza, o gênero e a habilidade pedidos.
    /// </summary>
    private static PKM? PidSearch(PKM basis, Goal goal)
    {
        const uint min = 27;
        if (basis.Generation is not (3 or 4) || basis.Format > 5 || basis.IsShiny || basis.Species == (ushort)Species.Unown || goal.Natures.Length == 0) return null;
        var info = basis.PersonalInfo;
        var ability = goal.AbilityIds.Length == 0 || info.GetAbilityAtIndex(0) == info.GetAbilityAtIndex(1) ? -1 : info.GetIndexOfAbility(goal.AbilityIds[0]);
        var gameCube = basis.Version == GameVersion.CXD; // Colosseum e XD usam outro sorteio, com a habilidade à parte
        var found = new List<(int Lost, uint Pid, uint Ability, int[] IVs)>();
        Span<uint> seeds = stackalloc uint[Math.Max(LCRNG.MaxCountSeedsIV, XDRNG.MaxCountSeedsIV)];
        for (uint hp = min; hp < 32; hp++)
        for (uint atk = min; atk < 32; atk++)
        for (uint def = min; def < 32; def++)
        for (uint spe = min; spe < 32; spe++)
        for (uint spa = min; spa < 32; spa++)
        for (uint spd = min; spd < 32; spd++)
        {
            var count = gameCube ? XDRNG.GetSeeds(seeds, hp, atk, def, spa, spd, spe) : LCRNGReversal.GetSeedsIVs(seeds, hp, atk, def, spa, spd, spe);
            foreach (var seed in seeds[..count])
            {
                var pid = gameCube ? (XDRNG.Next4(seed) & 0xFFFF0000) | (XDRNG.Next5(seed) >> 16) : (seed & 0xFFFF0000) | (LCRNG.Prev(seed) >> 16);
                var bit = (gameCube ? XDRNG.Next3(seed) >> 16 : pid) & 1;
                if (!goal.Natures.Contains((Nature)(pid % 25)) || (ability >= 0 && bit != ability)) continue;
                if (info.IsDualGender && EntityGender.GetFromPID(pid, info.Gender) != basis.Gender) continue;
                if (((pid >> 16) ^ (pid & 0xFFFF) ^ basis.TID16 ^ basis.SID16) < 8) continue; // não vira shiny sem pedir
                int[] ivs = [(int)hp, (int)atk, (int)def, (int)spe, (int)spa, (int)spd];
                found.Add((goal.Lost(ivs), pid, bit, ivs));
            }
        }
        foreach (var (_, pid, bit, ivs) in found.OrderBy(f => f.Lost).Take(150))
        {
            var c = basis.Clone();
            c.PID = pid;
            if (c.Format == 5) c.Nature = (Nature)(pid % 25);
            c.SetIVs(ivs);
            c.RefreshAbility((int)bit);
            MonEdit.Finish(c);
            if (Legality.IsLegal(c)) return c;
        }
        return null;
    }

    /// <summary>Os conjuntos que servem neste jogo primeiro, sem mudar a ordem entre os que empatam.</summary>
    public static List<Build> Rank(PKM pk, IReadOnlyList<Build> builds, byte level) =>
        [.. builds.OrderBy(b => Goal.From(pk, b, [], Math.Max(level, pk.CurrentLevel)).MissingMoves)];

    [Flags]
    private enum Part { None, IVs = 1, Nature = 2, Ability = 4, HyperTrain = 8, All = IVs | Nature | Ability }

    private sealed class Goal
    {
        public required ushort[] Moves { get; init; }
        public required ushort[] Ideal { get; init; }
        public required int[] AbilityIds { get; init; }
        public required int Item { get; init; }
        public required Nature[] Natures { get; init; }
        public required int[] EVs { get; init; }
        public required int[] IVs { get; init; }
        public required int HiddenPowerType { get; init; }
        public required MoveType? Tera { get; init; }
        public required byte Level { get; init; }
        private string[] _missingMoves = [];

        public static Goal From(PKM pk, Build b, IEnumerable<Build> others, byte level)
        {
            var probe = pk.Clone();
            probe.CurrentLevel = level;
            var learn = new LegalMoveInfo();
            learn.ReloadMoves(new LegalityAnalysis(probe));

            ushort[] Ids(IEnumerable<string> names) => names.Select(n => MoveId(n)).Where(m => m != 0 && m <= pk.MaxMoveID).ToArray();
            var slots = b.Moves.Select(Ids).ToList();
            var ideal = new List<ushort>();
            foreach (var slot in slots) if (slot.FirstOrDefault(m => !ideal.Contains(m)) is > 0 and var m) ideal.Add(m);

            var moves = new List<ushort>();
            var missing = new List<string>();
            foreach (var (slot, names) in slots.Zip(b.Moves))
            {
                if (slot.FirstOrDefault(m => learn.CanLearn(m) && !moves.Contains(m)) is > 0 and var m) moves.Add(m);
                else missing.Add(names[0]);
            }
            // Buracos: golpes dos outros conjuntos e, por fim, os que ele já tem.
            foreach (var m in others.SelectMany(o => o.Moves).SelectMany(Ids).Concat([pk.Move1, pk.Move2, pk.Move3, pk.Move4]))
                if (moves.Count < b.Moves.Length && m != 0 && learn.CanLearn(m) && !moves.Contains(m)) moves.Add(m);

            var hp = b.Moves.SelectMany(m => m).FirstOrDefault(m => m.StartsWith("Hidden Power ", StringComparison.Ordinal));
            var ivs = Enumerable.Repeat(pk.MaxIV, 6).ToArray();
            if (b.SpeedIV is { } spe && pk.Format >= 3) ivs[3] = spe;
            var hpType = hp is null || !moves.Concat(ideal).Contains((ushort)Move.HiddenPower) ? -1
                : Array.FindIndex(Names.Strings.HiddenPowerTypes.ToArray(), t => t == hp[13..]);
            if (hpType >= 0 && pk.Format is >= 3 and <= 7) HiddenPower.SetIVs(hpType, ivs, pk.Context);

            // O Smogon omite a habilidade quando é a primeira da espécie.
            var info = pk.PersonalInfo;
            var noAbility = pk.Format < 3 || pk.Context is EntityContext.Gen7b or EntityContext.Gen8a or EntityContext.Gen9a; // não têm efeito nesses jogos
            var abilities = noAbility || info.AbilityCount == 0 ? [] : b.Abilities.Length == 0 ? [info.GetAbilityAtIndex(0)]
                : b.Abilities.Select(AbilityId).Where(a => a > 0 && info.GetIndexOfAbility(a) >= 0).ToArray();
            return new()
            {
                Moves = [.. moves], Ideal = ideal.Count == b.Moves.Length ? [.. ideal] : [.. moves],
                AbilityIds = abilities, Item = ItemId(pk, b.Items.Concat(others.SelectMany(o => o.Items))),
                Natures = pk.Format < 3 ? [] : b.Natures.Select(NatureId).Where(n => n.IsFixed).ToArray(),
                EVs = b.EVs, IVs = ivs, HiddenPowerType = hpType, Level = level,
                Tera = b.Tera.Select(t => Array.IndexOf(Names.Strings.types, t)).Where(t => t >= 0).Select(t => (MoveType?)t).FirstOrDefault(),
                _missingMoves = [.. missing],
            };
        }

        /// <summary>Cópia com o conjunto aplicado, legal ou não. Nulo se a combinação não existir.</summary>
        public PKM? Stamp(PKM source, ushort[] moves, Part part, bool forText = false)
        {
            var c = source.Clone();
            c.CurrentLevel = Level;
            if (c.Format >= 2 && Item > 0) c.HeldItem = Item;
            if (c.Format >= 2) c.CurrentFriendship = 255;

            if (c is GBPKM gb)
            {
                if (part.HasFlag(Part.IVs))
                {
                    c.SetIVs(IVs);
                    if (HiddenPowerType >= 0) gb.SetHiddenPower(HiddenPowerType);
                    if (source.IsShiny && c.Format == 2) c.SetShiny(); // no Gen 2 o shiny vem dos próprios IVs
                }
                gb.MaxEVs();
            }
            else
            {
                if (c is IAwakened av) av.SetSuggestedAwakenedValues(c);
                else if (c is not IGanbaru) c.SetEVs(EVs);
                if (part.HasFlag(Part.IVs)) c.SetIVs(IVs);
                if (part.HasFlag(Part.HyperTrain))
                {
                    if (c is not IHyperTrain ht) return null;
                    if (!part.HasFlag(Part.IVs) || c.Format >= 7)
                    {
                        c.SetIVs([source.IV_HP, source.IV_ATK, source.IV_DEF, source.IV_SPE, source.IV_SPA, source.IV_SPD]);
                        for (var i = 0; i < 6; i++) if (c.GetIV(i) < 31 && IVs[i] == 31 && !ht.IsHyperTrained(i)) ht.HyperTrainInvert(i);
                    }
                }
                if (c is IGanbaru gv) gv.SetSuggestedGanbaruValues(c);

                if (part.HasFlag(Part.Ability) && AbilityIds.Length > 0 && !AbilityIds.Contains(c.Ability))
                    c.RefreshAbility(c.PersonalInfo.GetIndexOfAbility(AbilityIds[0]));
                var nature = c.Format >= 8 ? c.StatAlignment : c.Nature;
                if (part.HasFlag(Part.Nature) && Natures.Length > 0 && !Natures.Contains(nature))
                {
                    if (c.Format >= 8) c.StatAlignment = Natures[0];
                    else if (c.Format >= 5 || forText) c.Nature = Natures[0];
                    else
                    {
                        try { MonEdit.SetNature(c, Natures[0]); }
                        catch (InvalidOperationException) { return null; }
                    }
                }
            }

            Array.Resize(ref moves, 4);
            c.SetMoves(moves, true);
            if (Legal.IsPPUpAvailable(c)) c.SetMaximumPPUps(moves);
            if (c is IDynamaxLevel d) d.DynamaxLevel = d.GetSuggestedDynamaxLevel(c, requested: 10);
            if (c is ITeraType tera && Tera is { } type) tera.SetTeraType(type);
            if (c is IMoveShop8Mastery shop) shop.SetMoveShopFlags(moves, c);
            var la = new LegalityAnalysis(c);
            if (c is ITechRecord tr) tr.SetRecordFlags(moves, la.Info.EvoChainsAllGens.Get(c.Context));
            if (c is IPlusRecord plus && c.PersonalInfo is IPermitPlus permit) plus.SetPlusFlags(permit, la, true, true);
            if (la.Parsed && !MoveResult.AllValid(la.Info.Relearn)) c.SetRelearnMoves(la);
            MonEdit.Finish(c);
            return c;
        }

        public List<string> Missing(PKM c)
        {
            var notes = new List<string>();
            if (Natures.Length > 0 && !Natures.Contains(c.Format >= 8 ? c.StatAlignment : c.Nature))
                notes.Add($"A natureza ficou {Names.Nature(c.Format >= 8 ? c.StatAlignment : c.Nature)}, e não {Names.Nature(Natures[0])}.");
            if (AbilityIds.Length > 0 && !AbilityIds.Contains(c.Ability))
                notes.Add($"A habilidade ficou {Names.Ability(c.Ability)}, e não {Names.Ability(AbilityIds[0])}.");
            var ht = c as IHyperTrain;
            // No Gen 1 e 2 o IV de HP é calculado dos outros, e o shiny exige valores fixos.
            var low = Enumerable.Range(c.Format < 3 ? 1 : 0, c.Format < 3 ? 5 : 6)
                .Where(i => c.GetIV(i) < IVs[i] - (HiddenPowerType >= 0 ? 1 : 0) && ht?.IsHyperTrained(i) != true).ToList();
            if (low.Count > 0 && !(c.Format < 3 && (c.IsShiny || HiddenPowerType >= 0)))
                notes.Add("IVs abaixo do máximo: " + string.Join(", ", low.Select(i => $"{StatNames[i]} {c.GetIV(i)}")) + ".");
            var have = new[] { c.Move1, c.Move2, c.Move3, c.Move4 };
            if (!Ideal.All(have.Contains) && (_missingMoves.Length > 0 || !Moves.All(have.Contains)))
                notes.Add(_missingMoves.Length == 0 ? "Alguns golpes do conjunto não puderam entrar."
                    : $"Ele não aprende {string.Join(" nem ", _missingMoves)}.");
            return notes;
        }

        public int MissingMoves => _missingMoves.Length;

        /// <summary>O quanto falta para o máximo, com peso maior no atributo treinado.</summary>
        public int Lost(ReadOnlySpan<int> ivs)
        {
            var sum = 0;
            for (var i = 0; i < 6; i++) sum += Math.Max(0, IVs[i] - ivs[i]) * (EVs[i] >= 100 ? 4 : 1);
            return sum;
        }

        public int LostIVs(PKM c)
        {
            Span<int> ivs = stackalloc int[6];
            for (var i = 0; i < 6; i++) ivs[i] = c is IHyperTrain h && h.IsHyperTrained(i) ? 31 : c.GetIV(i);
            return Lost(ivs);
        }
    }

    private static readonly string[] StatNames = ["HP", "Atk", "Def", "Spe", "SpA", "SpD"];

    private static Dictionary<string, int> Index(IReadOnlyList<string> names)
    {
        var map = new Dictionary<string, int>();
        for (var i = 1; i < names.Count; i++) if (BuildBook.Key(names[i]) is { Length: > 0 } k) map.TryAdd(k, i);
        return map;
    }

    private static readonly Lazy<Dictionary<string, int>> MoveIds = new(() => Index(Names.Strings.movelist));
    private static readonly Lazy<Dictionary<string, int>> AbilityIndex = new(() => Index(Names.Strings.abilitylist));
    private static readonly Dictionary<EntityContext, Dictionary<string, int>> ItemIndex = [];

    internal static ushort MoveId(string name) =>
        (ushort)(name.StartsWith("Hidden Power", StringComparison.Ordinal) ? (int)Move.HiddenPower : MoveIds.Value.GetValueOrDefault(BuildBook.Key(name)));
    internal static int AbilityId(string name) => AbilityIndex.Value.GetValueOrDefault(BuildBook.Key(name));
    private static Nature NatureId(string name) => (Nature)Array.IndexOf(Names.Strings.natures, name);

    /// <summary>O primeiro item da lista que existe e pode ser segurado neste jogo; 0 se nenhum.</summary>
    internal static int ItemId(PKM pk, IEnumerable<string> names)
    {
        if (pk.Format < 2) return 0;
        if (!ItemIndex.TryGetValue(pk.Context, out var map))
            ItemIndex[pk.Context] = map = Index(Names.Strings.GetItemStrings(pk.Context, pk.Version).ToArray());
        return names.Select(n => map.GetValueOrDefault(n == "Stick" ? "leek" : BuildBook.Key(n))).FirstOrDefault(i => i > 0 && ItemRestrictions.IsHeldItemAllowed(i, pk.Context));
    }
}
