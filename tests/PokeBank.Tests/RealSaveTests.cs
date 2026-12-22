using PokeBank.Engine;

namespace PokeBank.Tests;

/// <summary>
/// Roda contra saves de verdade quando POKEBANK_SAVES aponta para uma pasta. Eles não ficam no repositório.
/// </summary>
public class RealSaveTests
{
    public static IEnumerable<object[]> Files()
    {
        var dir = Environment.GetEnvironmentVariable("POKEBANK_SAVES");
        if (!Directory.Exists(dir)) return [[""]];
        return Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Select(f => new object[] { Path.GetRelativePath(dir, f) });
    }

    // Estes não podem abrir: duas ROM hacks e um save sem um bloco interno.
    private static readonly string[] Refused = ["unbound.sav", "radicalred.sav", "sword2"];

    private static SaveSession? Open(string file)
    {
        if (file == "") return null;
        var name = Path.GetFileName(file);
        var s = SaveSession.Open(File.ReadAllBytes(Path.Combine(Environment.GetEnvironmentVariable("POKEBANK_SAVES")!, file)), name, out var error);
        Assert.Equal(Refused.Contains(name), s is null);
        Assert.Equal(s is null, error.Length > 0);
        return s;
    }

    [Theory, MemberData(nameof(Files))]
    public void Mover_e_editar_sobrevive_a_regravacao(string file)
    {
        if (Open(file) is not { } s) return;
        var before = s.All().Select(m => m.Mon.Species).Order().ToList();
        var from = s.All().FirstOrDefault(m => !m.At.IsParty && !s.IsLocked(m.At));
        var to = s.FirstEmpty(s.Save.BoxCount - 1);
        if (from.Mon is null || to is null) return;
        var pk = from.Mon.Clone();
        pk.CurrentLevel = 42;
        s.Set(from.At, pk);
        s.Move(from.At, to.Value);

        var again = SaveSession.Open(s.Write(), Path.GetFileName(file), out _)!;
        Assert.True(again.Save.ChecksumsValid);
        Assert.Equal(before, again.All().Select(m => m.Mon.Species).Order());
        Assert.Contains(again.All(), m => m.Mon.CurrentLevel == 42 && m.Mon.Species == pk.Species);
    }

    [Theory, MemberData(nameof(Files))]
    public void Save_de_DS_passa_pelo_DeSmuME_e_volta(string file)
    {
        if (Open(file) is not { IsDS: true } s) return;
        var dsv = SaveSession.Open(s.WriteDsv(), "jogo.dsv", out var error);
        Assert.Equal("", error);
        Assert.Equal(s.WriteRaw(), dsv!.WriteRaw());
        Assert.Equal(s.All().Select(m => m.Mon.EncryptionConstant), dsv.All().Select(m => m.Mon.EncryptionConstant));

        // Editar dentro do .dsv: o rodapé fica igual e o jogo lê a mudança.
        var (at, mon) = dsv.All().First(m => !dsv.IsLocked(m.At));
        var pk = mon.Clone();
        pk.CurrentLevel = 42;
        dsv.Set(at, pk);
        var written = dsv.Write();
        Assert.Equal(s.WriteDsv()[^DeSmuMe.FooterSize..], written[^DeSmuMe.FooterSize..]);
        var again = SaveSession.Open(written, "jogo.srm", out _)!;
        Assert.True(again.Save.ChecksumsValid);
        Assert.Equal(42, again.Get(at).CurrentLevel);
    }

    [Theory, MemberData(nameof(Files))]
    public void Converte_para_todos_os_outros_saves(string file)
    {
        if (Open(file) is not { } s) return;
        var mons = s.All().Select(m => m.Mon).Where(m => !m.IsEgg).DistinctBy(m => m.Species).Take(8).ToList();
        foreach (var game in EngineTests.AllGames)
        {
            var target = SaveSession.Blank(game);
            foreach (var pk in mons)
            {
                var plan = Transfer.Plan(pk, target.Save, null, out var why);
                if (plan is null) { Assert.NotNull(why); continue; }
                Assert.Equal(pk.Species, plan.Result.Species);
                Assert.Equal(target.Save.PKMType, plan.Result.GetType());
                target.Receive(new(0, 0), plan.Result);
                Assert.Equal(pk.Species, target.Get(new(0, 0)).Species);
            }
        }
    }
}
