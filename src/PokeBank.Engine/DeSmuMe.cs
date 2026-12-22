using System.Buffers.Binary;

namespace PokeBank.Engine;

/// <summary>
/// O arquivo .dsv do DeSmuME: o save puro do DS seguido de um rodapé de 122 bytes. O Manic EMU usa o
/// mesmo conteúdo, com a extensão .srm, no núcleo DeSmuME, e converte sozinho ao trocar de núcleo.
/// Sem o rodapé, o DeSmuME trata um .dsv como vazio e apaga o progresso, por isso ele nunca pode faltar.
/// </summary>
public static class DeSmuMe
{
    /// <summary>Tamanho do save de todos os jogos de Pokémon de DS.</summary>
    public const int CardSize = 0x80000;
    public const int FooterSize = 122;

    private static ReadOnlySpan<byte> Text => "|<--Snip above here to create a raw sav by excluding this DeSmuME savedata footer:"u8;
    private static ReadOnlySpan<byte> Cookie => "|-DESMUME SAVE-|"u8;

    public static bool HasFooter(ReadOnlySpan<byte> file) => file.Length > FooterSize && file.EndsWith(Cookie);
    public static bool IsState(ReadOnlySpan<byte> file) => file.StartsWith("DeSmuME SState"u8);

    /// <summary>Rodapé para um conteúdo de <paramref name="size"/> bytes, como o DeSmuME o escreve.</summary>
    public static byte[] Footer(int size)
    {
        var footer = new byte[FooterSize];
        Text.CopyTo(footer);
        // Tamanho gravado, tamanho total, tipo do chip, bytes de endereço, tamanho do chip, versão.
        int[] info = [size, size, size switch { 0x40000 => 5, 0x80000 => 6, 0x100000 => 7, _ => 0 }, 3, size, 0];
        for (var i = 0; i < info.Length; i++) BinaryPrimitives.WriteInt32LittleEndian(footer.AsSpan(Text.Length + i * 4), info[i]);
        Cookie.CopyTo(footer.AsSpan(FooterSize - Cookie.Length));
        return footer;
    }

    /// <summary>Se o rodapé descreve mesmo um conteúdo deste tamanho.</summary>
    internal static bool Describes(ReadOnlySpan<byte> footer, int size) =>
        footer.StartsWith(Text) && BinaryPrimitives.ReadInt32LittleEndian(footer[(Text.Length + 4)..]) == size;
}

/// <summary>O que envolve o save dentro do arquivo do emulador, guardado para devolver tudo igual.</summary>
internal sealed record Wrapper(byte[] Tail, byte[] Footer)
{
    public static readonly Wrapper None = new([], []);

    /// <summary>Separa o save do rodapé do DeSmuME, se houver.</summary>
    public static (byte[] Raw, Wrapper Wrapper) Open(byte[] file)
    {
        if (!DeSmuMe.HasFooter(file)) return (file, None);
        var payload = file.AsSpan(0, file.Length - DeSmuMe.FooterSize);
        var footer = file.AsSpan(payload.Length).ToArray();

        // O DeSmuME só cresce o arquivo até onde o jogo já escreveu; o resto do chip lê como 0xFF.
        var raw = new byte[DeSmuMe.CardSize];
        raw.AsSpan().Fill(0xFF);
        payload[..Math.Min(payload.Length, raw.Length)].CopyTo(raw);
        var tail = payload.Length > raw.Length ? payload[raw.Length..].ToArray() : [];

        var total = raw.Length + tail.Length;
        return (raw, new(tail, DeSmuMe.Describes(footer, total) ? footer : DeSmuMe.Footer(total)));
    }

    public byte[] Wrap(byte[] raw) => Footer.Length == 0 ? raw : [.. raw, .. Tail, .. Footer];
}
