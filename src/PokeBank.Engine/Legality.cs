using PKHeX.Core;
using PKHeX.Core.AutoMod;

namespace PokeBank.Engine;

public sealed record LegalOutcome(PKM? Mon, string Message)
{
    public bool Ok => Mon is not null;
}

/// <summary>Análise e correção de legalidade, sem internet.</summary>
public static class Legality
{
    // O Auto Legality Mod usa configurações estáticas: uma geração por vez.
    private static readonly Lock Gate = new();

    static Legality()
    {
        APILegality.EnableDevMode = true; // não consulta a internet para comparar versões
        APILegality.ForceLevel100for50 = false;
        APILegality.SetAllLegalRibbons = false;
        APILegality.Timeout = 12;
        Legalizer.EnableEasterEggs = false;
    }

    public static bool IsLegal(PKM pk) => new LegalityAnalysis(pk).Valid;

    public static (bool Valid, string Report) Analyze(PKM pk)
    {
        var la = new LegalityAnalysis(pk);
        return (la.Valid, LegalityFormatting.Report(la, "en"));
    }

    /// <summary>Cria um Pokémon legal a partir de um texto do Showdown, com o treinador do save.</summary>
    public static LegalOutcome FromShowdown(SaveFile sav, string text)
    {
        var set = new ShowdownSet(text);
        if (set.Species == 0) return new(null, "Não reconheci o Pokémon no texto.");
        if (set.InvalidLines.Count > 0)
            return new(null, "Linhas não reconhecidas: " + string.Join("; ", set.InvalidLines.Select(l => l.Value)));
        if (!sav.Personal.IsPresentInGame(set.Species, set.Form))
            return new(null, $"{Names.Species(set.Species)} não existe em {Names.Game(sav)}.");
        var made = Regenerate(sav, set);
        return made is null ? new(null, "Não existe uma versão legal com essa combinação neste jogo.") : new(made, "Criado e legal.");
    }

    /// <summary>
    /// Recria o Pokémon a partir de um encontro real, mantendo o que for possível.
    /// Nunca altera o original; devolve falha se não houver versão legal.
    /// </summary>
    public static LegalOutcome Fix(SaveFile sav, PKM pk)
    {
        if (IsLegal(pk)) return new(pk.Clone(), "Já estava legal.");
        if (pk.IsEgg) return new(null, "Ovos não podem ser legalizados automaticamente.");
        var made = Regenerate(sav, new ShowdownSet(pk));
        if (made is null) return new(null, "Não encontrei uma versão legal com esses golpes, habilidade e forma.");

        // Mantém o treinador original quando isso continua legal.
        var owned = made.Clone();
        owned.OriginalTrainerName = pk.OriginalTrainerName;
        owned.OriginalTrainerGender = pk.OriginalTrainerGender;
        owned.TID16 = pk.TID16;
        owned.SID16 = pk.SID16;
        if (owned.IsShiny != made.IsShiny) owned.SetIsShiny(made.IsShiny);
        owned.RefreshChecksum();
        if (pk.OriginalTrainerName.Length > 0 && IsLegal(owned)) return new(owned, "Legalizado, com o treinador original.");
        return new(made, "Legalizado. O treinador original passou a ser o deste save.");
    }

    private static PKM? Regenerate(SaveFile sav, ShowdownSet set)
    {
        lock (Gate)
        {
            var regen = new RegenTemplate(set, sav.Generation);
            var template = EntityBlank.GetBlank(sav);
            if (template.Version == 0) template.Version = sav.Version;
            EncounterMovesetGenerator.OptimizeCriteria(template, sav);
            template.ApplySetDetails(regen);
            // Chamada direta: a versão com Task.Result do mod trava no navegador, que só tem uma thread.
            var made = sav.GetLegalFromTemplate(template, regen, out var status);
            if (status != LegalizationResult.Regenerated) return null;
            if (!IsLegal(made)) return null;
            made.ResetPartyStats();
            made.RefreshChecksum();
            return made;
        }
    }
}
