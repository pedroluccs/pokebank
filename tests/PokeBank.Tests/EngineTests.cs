using PKHeX.Core;
using PokeBank.Engine;

[assembly: CollectionBehavior(DisableTestParallelization = true)] // o PKHeX usa configurações globais

namespace PokeBank.Tests;

public class EngineTests
{
    private static PKM Make(SaveSession s, string text)
    {
        var made = Legality.FromShowdown(s.Save, text);
        Assert.True(made.Ok, made.Message);
        return made.Mon!;
    }

    public static readonly GameVersion[] AllGames = [GameVersion.E, GameVersion.HG, GameVersion.B2, GameVersion.OR,
        GameVersion.UM, GameVersion.GE, GameVersion.SW, GameVersion.BD, GameVersion.PLA, GameVersion.VL, GameVersion.ZA];

    public static TheoryData<GameVersion> Games => [.. AllGames];

    [Theory, MemberData(nameof(Games))]
    public void Gera_grava_e_rele_em_cada_jogo(GameVersion game)
    {
        var s = SaveSession.Blank(game);
        var pk = Make(s, "Pikachu\nLevel: 50");
        var at = new SlotRef(0, 3);
        s.Receive(at, pk);
        Assert.Equal((ushort)Species.Pikachu, s.Get(at).Species);
        var copy = MonBytes.Read(MonBytes.Write(pk), MonBytes.FormatOf(pk))!;
        Assert.Equal(pk.GetType(), copy.GetType());
        Assert.Equal((pk.PID, pk.Move1, pk.Nickname, pk.CurrentLevel), (copy.PID, copy.Move1, copy.Nickname, copy.CurrentLevel));
    }

    [Fact]
    public void Move_e_troca_sem_perder_ninguem()
    {
        var s = SaveSession.Blank(GameVersion.SW);
        s.Set(new(0, 0), Make(s, "Pikachu\nLevel: 20"));
        s.Set(new(0, 1), Make(s, "Eevee\nLevel: 20"));
        s.Move(new(0, 0), new(0, 1));
        s.Move(new(0, 1), new(2, 5));
        Assert.Equal((ushort)Species.Eevee, s.Get(new(0, 0)).Species);
        Assert.Equal((ushort)Species.Pikachu, s.Get(new(2, 5)).Species);
        Assert.Equal(2, s.All().Count());
    }

    [Fact]
    public void Equipe_nunca_fica_vazia()
    {
        var s = SaveSession.Blank(GameVersion.SW);
        s.Set(new(-1, 0), Make(s, "Pikachu\nLevel: 20"));
        Assert.Throws<InvalidOperationException>(() => s.Move(new(-1, 0), new(0, 0)));
        Assert.Equal(1, s.Save.PartyCount);
        Assert.Equal(0, s.Get(new(0, 0)).Species);
    }

    [Fact]
    public void Legaliza_um_pokemon_adulterado()
    {
        var s = SaveSession.Blank(GameVersion.VL);
        var pk = Make(s, "Garchomp\nLevel: 80");
        pk.Ball = (byte)Ball.Cherish;
        pk.MetLocation = 9999;
        pk.RefreshChecksum();
        Assert.False(Legality.IsLegal(pk));
        var ok = Legality.Fix(s.Save, pk);
        Assert.True(ok.Ok, ok.Message);
        Assert.True(Legality.IsLegal(ok.Mon!));
        Assert.Equal((ushort)Species.Garchomp, ok.Mon!.Species);
    }

    [Fact]
    public void Ida_e_volta_recupera_os_dados_originais_e_mantem_o_progresso()
    {
        var alpha = SaveSession.Blank(GameVersion.OR, "Pedro");
        var emerald = SaveSession.Blank(GameVersion.E, "May");
        var original = Make(alpha, "Sceptile\nAbility: Unburden\nShiny: Yes\nLevel: 60");
        var history = new MonHistory();

        var down = Transfer.Plan(original, emerald.Save, history, out var no)!;
        Assert.Null(no);
        Assert.True(down.Backwards);
        Assert.NotEmpty(down.Notes);
        Assert.IsType<PK3>(down.Result);
        Assert.True(down.Result.IsShiny);
        history.Record(original, down.Result, "Emerald");

        var played = down.Result.Clone();
        played.CurrentLevel = 75;
        Assert.Contains(MonHistory.SoulOf(played)!, history.Souls);

        var back = Transfer.Plan(played, alpha.Save, history, out _)!;
        Assert.True(back.Restored);
        Assert.False(back.Backwards);
        Assert.Equal(original.PID, back.Result.PID);
        Assert.Equal(original.Ability, back.Result.Ability);
        Assert.Equal(original.MetLocation, back.Result.MetLocation);
        Assert.Equal(75, back.Result.CurrentLevel);
        Assert.True(back.Legal);
    }

    [Fact]
    public void Recusa_especie_que_nao_existe_no_jogo()
    {
        var violet = SaveSession.Blank(GameVersion.VL);
        var emerald = SaveSession.Blank(GameVersion.E);
        Assert.Null(Transfer.Plan(Make(violet, "Baxcalibur\nLevel: 60"), emerald.Save, null, out var why));
        Assert.Contains("Baxcalibur", why);
    }

    [Theory]
    [InlineData(GameVersion.HG)]
    [InlineData(GameVersion.SW)]
    [InlineData(GameVersion.VL)]
    public void Recebe_eventos(GameVersion game)
    {
        var s = SaveSession.Blank(game);
        var gifts = Events.For(s.Save);
        Assert.NotEmpty(gifts);
        Assert.True(Events.Receive(gifts[0], s.Save).Ok);
    }
}

public class EditTests
{
    [Theory]
    [InlineData(GameVersion.E)]
    [InlineData(GameVersion.HG)]
    [InlineData(GameVersion.B2)]
    [InlineData(GameVersion.SW)]
    [InlineData(GameVersion.VL)]
    public void Editar_um_traco_preserva_os_outros(GameVersion game)
    {
        var s = SaveSession.Blank(game);
        var pk = Legality.FromShowdown(s.Save, "Eevee\nLevel: 30").Mon!;
        MonEdit.SetShiny(pk, true);
        MonEdit.SetGender(pk, 1);
        MonEdit.SetNature(pk, Nature.Timid);
        Assert.Equal((true, (byte)1, Nature.Timid), (pk.IsShiny, pk.Gender, pk.Nature));
        MonEdit.SetSpecies(pk, (ushort)Species.Pikachu);
        Assert.Equal((30, true, "Pikachu"), (pk.CurrentLevel, pk.IsShiny, Names.Species(pk.Species)));
        MonEdit.SetShiny(pk, false);
        Assert.Equal((false, Nature.Timid), (pk.IsShiny, pk.Nature));
    }
}
