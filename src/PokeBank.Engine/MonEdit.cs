using PKHeX.Core;

namespace PokeBank.Engine;

/// <summary>
/// Edições que mexem em mais de um campo. Nos Gen 3 e 4 o PID define natureza, gênero, habilidade e
/// shiny juntos, então mudar um deles precisa preservar os outros.
/// </summary>
public static class MonEdit
{
    public static void SetSpecies(PKM pk, ushort species, byte form = 0)
    {
        var (level, shiny, nicknamed) = (pk.CurrentLevel, pk.IsShiny, pk.IsNicknamed);
        pk.Species = species;
        pk.Form = form;
        pk.CurrentLevel = level; // a curva de experiência muda com a espécie
        pk.SetGender(pk.GetSaneGender());
        pk.RefreshAbility(Math.Clamp(pk.AbilityNumber switch { 4 => 2, 2 => 1, _ => 0 }, 0, Math.Max(0, pk.PersonalInfo.AbilityCount - 1)));
        if (!nicknamed) pk.ClearNickname();
        KeepShiny(pk, shiny);
        Finish(pk);
    }

    public static void SetNature(PKM pk, Nature nature)
    {
        var (shiny, gender) = (pk.IsShiny, pk.Gender);
        if (pk.Format is 3 or 4) Reroll(pk, nature, gender, shiny);
        else pk.Nature = pk.StatAlignment = nature; // SetNature do PKHeX, no Gen 8+, só imita uma Mint
        Finish(pk);
    }

    public static void SetGender(PKM pk, byte gender)
    {
        var shiny = pk.IsShiny;
        if (pk.Format is 3 or 4) Reroll(pk, pk.Nature, gender, shiny);
        else { pk.SetGender(gender); KeepShiny(pk, shiny); }
        Finish(pk);
    }

    public static void SetShiny(PKM pk, bool shiny)
    {
        if (pk.Format is 3 or 4) Reroll(pk, pk.Nature, pk.Gender, shiny);
        else pk.SetIsShiny(shiny);
        Finish(pk);
    }

    public static void Finish(PKM pk)
    {
        pk.ResetPartyStats();
        pk.RefreshChecksum();
    }

    private static void KeepShiny(PKM pk, bool shiny)
    {
        if (pk.IsShiny != shiny) pk.SetIsShiny(shiny);
    }

    /// <summary>Procura um PID que satisfaça tudo de uma vez, construindo o shiny a partir do TID/SID.</summary>
    private static void Reroll(PKM pk, Nature nature, byte gender, bool shiny)
    {
        var ability = pk.AbilityNumber == 2 ? 1u : 0u;
        var ratio = pk.PersonalInfo.Gender;
        var form = pk.Form;
        var rnd = Util.Rand;
        for (var i = 0; i < 4_000_000; i++)
        {
            var low = (uint)rnd.Next(0x10000);
            var high = shiny ? low ^ pk.TID16 ^ pk.SID16 ^ (uint)rnd.Next(8) : (uint)rnd.Next(0x10000);
            var pid = (high << 16) | low;
            if (pid % 25 != (uint)nature || (pid & 1) != ability) continue;
            if (ratio is > 0 and < 254 && EntityGender.GetFromPID(pid, ratio) != gender) continue;
            if (pk is { Format: 3, Species: (ushort)Species.Unown } && EntityPID.GetUnownForm3(pid) != form) continue;
            if (((pid >> 16 ^ pid & 0xFFFF ^ pk.TID16 ^ pk.SID16) < 8) != shiny) continue;
            pk.PID = pid;
            if (pk.Format == 4) { pk.Nature = nature; pk.Gender = gender; }
            return;
        }
        throw new InvalidOperationException("Não existe um PID com essa combinação de natureza, gênero e shiny.");
    }
}
