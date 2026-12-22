using PKHeX.Core;
using PokeBank.Engine;

namespace PokeBank.Tests;

public class PerfectTests
{
    // Exemplos escritos para o teste, no mesmo formato dos dados reais.
    private const string Json = """
        {
          "Garchomp": { "hackmons": { "Ignorado": { "moves": ["Splash"] } },
            "uu": { "Segundo": { "moves": ["Earthquake", "Dragon Claw", "Fire Blast", "Stone Edge"], "nature": "Naive", "item": "Life Orb", "evs": { "atk": 252, "spe": 252, "hp": 4 } } },
            "ou": { "Primeiro": { "moves": ["Swords Dance", "Earthquake", ["Outrage", "Dragon Claw"], "Stone Edge"], "ability": "Rough Skin",
              "nature": ["Jolly", "Adamant"], "item": ["Garchompite", "Leftovers"], "ivs": { "atk": 0 }, "evs": { "atk": 252, "spd": 4, "spe": 252 }, "teratypes": "Steel" } } },
          "Zapdos": { "ou": { "Ofensivo": { "moves": ["Thunderbolt", "Drill Peck", "Agility", "Light Screen"], "nature": "Timid", "item": "Leftovers", "evs": { "hp": 4, "spa": 252, "spe": 252 }, "ivs": [] } } },
          "Farfetch’d": { "ou": { "A": { "moves": ["Slash"] } } },
          "Snorlax": { "ou": { "A": { "moves": ["Body Slam", "Earthquake", "Rest", "Self-Destruct"] } } }
        }
        """;

    private static readonly BuildBook Book = new(9, Json);

    private static (SaveFile Sav, PKM Mon) Make(GameVersion game, string text)
    {
        var sav = SaveSession.Blank(game).Save;
        var made = Legality.FromShowdown(sav, text);
        Assert.True(made.Ok, made.Message);
        return (sav, made.Mon!);
    }

    private static PerfectOutcome Run(SaveFile sav, PKM pk, byte level = 100)
    {
        var builds = Perfect.Rank(pk, Book.Find(pk), level);
        return Perfect.Apply(sav, pk, builds[0], builds.Skip(1), level);
    }

    [Fact]
    public void Escolhe_o_nivel_competitivo_e_ignora_regras_malucas()
    {
        var (_, pk) = Make(GameVersion.VL, "Garchomp\nLevel: 50");
        Assert.Equal(["Primeiro", "Segundo"], Book.Find(pk).Select(b => b.Name));
        pk.Species = (ushort)Species.Gible;
        Assert.Equal("Primeiro", Book.Find(pk)[0].Name); // sem conjunto próprio, usa o da evolução
        pk.Species = (ushort)Species.Farfetchd;
        Assert.Single(Book.Find(pk));
    }

    public static TheoryData<GameVersion> Modern => [GameVersion.B2, GameVersion.OR, GameVersion.UM, GameVersion.BD, GameVersion.VL];

    [Theory, MemberData(nameof(Modern))]
    public void Fica_perfeito_legal_e_com_o_mesmo_dono(GameVersion game)
    {
        var (sav, pk) = Make(game, "Garchomp\nLevel: 60\nBold Nature\nIVs: 3 HP / 5 Atk / 7 Spe");
        var before = pk.Data.ToArray();
        var done = Run(sav, pk).Mon!;
        Assert.True(before.AsSpan().SequenceEqual(pk.Data)); // o original não muda
        Assert.True(Legality.IsLegal(done));
        Assert.Equal((pk.Species, pk.OriginalTrainerName, pk.TID16, (byte)100), (done.Species, done.OriginalTrainerName, done.TID16, done.CurrentLevel));
        Assert.Contains(done.Format >= 8 ? done.StatAlignment : done.Nature, new[] { Nature.Jolly, Nature.Adamant, Nature.Naive });
        Assert.Equal((252, 252), (done.EV_ATK, done.EV_SPE));
        for (var i = 0; i < 6; i++) Assert.True(done.GetIV(i) == 31 || done is IHyperTrain h && h.IsHyperTrained(i));
        Assert.True(done.HeldItem > 0 && ItemRestrictions.IsHeldItemAllowed(done));
        Assert.All(new[] { done.Move1, done.Move2, done.Move3, done.Move4 }, m => Assert.NotEqual(0, m));
    }

    [Theory, InlineData(GameVersion.E), InlineData(GameVersion.FR), InlineData(GameVersion.HG), InlineData(GameVersion.Pt)]
    public void Lendario_antigo_ganha_natureza_certa_e_IVs_altos(GameVersion game)
    {
        var (sav, pk) = Make(game, "Zapdos\nLevel: 60\nBold Nature");
        var done = Run(sav, pk).Mon!;
        Assert.True(Legality.IsLegal(done));
        Assert.Equal(Nature.Timid, done.Nature);
        Assert.InRange(new[] { done.IV_HP, done.IV_ATK, done.IV_DEF, done.IV_SPE, done.IV_SPA, done.IV_SPD }.Min(), 27, 31);
    }

    [Theory, InlineData(GameVersion.RD), InlineData(GameVersion.C)]
    public void Primeiras_geracoes_ficam_no_maximo(GameVersion game)
    {
        var (sav, pk) = Make(game, "Snorlax\nLevel: 40");
        var done = Run(sav, pk).Mon!;
        Assert.True(Legality.IsLegal(done));
        Assert.Equal((15, 15, 65535), (done.IV_ATK, done.IV_SPE, done.EV_HP));
    }

    [Fact]
    public void Nunca_baixa_o_nivel_e_recusa_ovo()
    {
        var (sav, pk) = Make(GameVersion.VL, "Garchomp\nLevel: 80");
        Assert.Equal(80, Run(sav, pk, 50).Mon!.CurrentLevel);
        pk.IsEgg = true;
        Assert.Null(Run(sav, pk).Mon);
    }

    [Fact]
    public void Shiny_continua_shiny()
    {
        var (sav, pk) = Make(GameVersion.HG, "Garchomp\nLevel: 60\nShiny: Yes");
        Assert.True(Run(sav, pk).Mon!.IsShiny);
    }
}
