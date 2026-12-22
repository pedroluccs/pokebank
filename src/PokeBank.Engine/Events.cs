using PKHeX.Core;

namespace PokeBank.Engine;

/// <summary>Banco de eventos oficiais (Wondercards) que vem no PKHeX.</summary>
public static class Events
{
    public static IReadOnlyList<MysteryGift> For(SaveFile sav) =>
        [.. EncounterEvent.GetAllEvents().Where(g => g.IsEntity && g.Species > 0 && g.Context == sav.Context
            && sav.Personal.IsPresentInGame(g.Species, g.Form))
            .OrderBy(g => g.Species).ThenBy(g => g.CardID)];

    public static LegalOutcome Receive(MysteryGift gift, SaveFile sav)
    {
        var made = gift.ConvertToPKM(sav);
        var pk = EntityConverter.ConvertToType(made, sav.PKMType, out _);
        if (pk is null || pk.Species == 0) return new(null, "Este evento não pode ser recebido neste save.");
        pk.ResetPartyStats();
        pk.RefreshChecksum();
        return new(pk, Legality.IsLegal(pk) ? "Evento recebido." : "Evento recebido, mas o verificador apontou um problema (idioma ou versão do save).");
    }
}
