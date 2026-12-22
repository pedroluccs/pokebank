using System.Buffers.Binary;
using PKHeX.Core;
using PokeBank.Engine;

namespace PokeBank.Tests;

/// <summary>O caminho DeSmuME no PC, PokeBank, Manic EMU no iPhone, e de volta.</summary>
public class DeSmuMeTests
{
    // O PKHeX não grava saves vazios da geração 4: ela é coberta com saves de verdade em RealSaveTests.
    public static IEnumerable<object[]> Games() => new[] { GameVersion.B, GameVersion.W, GameVersion.B2, GameVersion.W2 }.Select(g => new object[] { g });

    private static byte[] Raw(GameVersion game)
    {
        var s = SaveSession.Blank(game);
        s.Receive(new(0, 0), Legality.FromShowdown(s.Save, "Lucario\nLevel: 50").Mon!);
        return s.WriteRaw();
    }

    private static SaveSession Open(byte[] file, string name) => SaveSession.Open(file, name, out var error) ?? throw new Exception(error);

    [Theory, MemberData(nameof(Games))]
    public void Edita_um_dsv_sem_tocar_no_rodape(GameVersion game)
    {
        var raw = Raw(game);
        // Um rodapé como o que o Manic EMU escreve: tipo e tamanho do chip zerados.
        var footer = DeSmuMe.Footer(raw.Length);
        BinaryPrimitives.WriteInt32LittleEndian(footer.AsSpan(82 + 8), 0);
        BinaryPrimitives.WriteInt32LittleEndian(footer.AsSpan(82 + 16), 0);

        var s = Open([.. raw, .. footer], "Pokemon.dsv");
        var pk = s.Get(new(0, 0)).Clone();
        pk.CurrentLevel = 77;
        s.Set(new(3, 5), pk);
        var file = s.Write();

        Assert.Equal(DeSmuMe.CardSize + 122, file.Length);
        Assert.Equal(footer, file[^122..]);
        var again = Open(file, "Pokemon.dsv");
        Assert.True(again.Save.ChecksumsValid);
        Assert.Equal(77, again.Get(new(3, 5)).CurrentLevel);
        Assert.Equal(file, again.Write());
    }

    [Theory, MemberData(nameof(Games))]
    public void Converte_entre_puro_e_dsv_sem_perder_nada(GameVersion game)
    {
        var raw = Raw(game);
        var fromRaw = Open(raw, "Pokemon.sav");
        var dsv = fromRaw.WriteDsv();
        Assert.Equal(raw, fromRaw.Write());
        Assert.Equal(dsv, fromRaw.WriteFor("Pokemon.dsv"));

        // As mesmas validações que o DeSmuME e o Manic EMU fazem ao abrir.
        Assert.Equal("|-DESMUME SAVE-|"u8.ToArray(), dsv[^16..]);
        int Field(int i) => BinaryPrimitives.ReadInt32LittleEndian(dsv.AsSpan(dsv.Length - 40 + i * 4));
        Assert.Equal([dsv.Length - 122, dsv.Length - 122, 6, 3, 0x80000, 0], Enumerable.Range(0, 6).Select(Field));

        // No Manic EMU o mesmo conteúdo fica num arquivo .srm.
        var fromManic = Open(dsv, "Pokemon.srm");
        Assert.Equal(dsv, fromManic.Write());
        Assert.Equal(raw, fromManic.WriteRaw());
    }

    [Fact]
    public void Dsv_de_tamanho_incomum_abre_e_volta_inteiro()
    {
        var raw = Raw(GameVersion.W2);
        // Chip configurado como 8 Mbit no DeSmuME.
        byte[] extra = [.. raw, .. Enumerable.Repeat((byte)0xAB, 0x80000)];
        byte[] big = [.. extra, .. DeSmuMe.Footer(extra.Length)];
        Assert.Equal(big, Open(big, "a.dsv").Write());

        // Rodapé com tamanho errado é refeito, para o emulador não descartar o save.
        byte[] wrong = [.. raw, .. DeSmuMe.Footer(0x40000)];
        Assert.Equal(DeSmuMe.Footer(0x80000), Open(wrong, "a.dsv").Write()[^122..]);
    }

    [Fact]
    public void Save_state_e_recusado_com_explicacao()
    {
        Assert.Null(SaveSession.Open([.. "DeSmuME SState\0"u8, .. new byte[0x80000]], "a.ds1", out var error));
        Assert.Contains("save state", error);
    }

    [Fact]
    public void So_saves_de_DS_ganham_rodape()
    {
        var s = SaveSession.Blank(GameVersion.X);
        Assert.False(s.IsDS);
        Assert.Equal(s.Write(), s.WriteFor("a.dsv"));
    }
}
