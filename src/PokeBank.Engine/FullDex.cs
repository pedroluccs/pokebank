using PKHeX.Core;

namespace PokeBank.Engine;

public enum DexStep { Same, Pull, Push, Conflict }

/// <summary>As regras de sincronização de saves do FullDex, para os dois lados sempre concordarem.</summary>
public static class FullDex
{
    /// <summary>A identificação que o FullDex dá ao conteúdo de um save (CloudSaves::Hash).</summary>
    public static string Hash(ReadOnlySpan<byte> data)
    {
        var h = 1469598103934665603UL;
        foreach (var b in data) h = unchecked((h ^ b) * 1099511628211UL);
        return $"fnv64-{h:x16}-{data.Length}";
    }

    /// <summary>
    /// Quem mudou desde a última vez que os dois lados eram iguais (<paramref name="last"/>, vazio se nunca foram).
    /// </summary>
    public static DexStep Decide(string here, string last, string cloud) =>
        here == cloud ? DexStep.Same : here == last ? DexStep.Pull : cloud == last ? DexStep.Push : DexStep.Conflict;

    /// <summary>O nome que o FullDex dá ao save deste jogo e idioma, ou null se ele não roda o jogo.</summary>
    public static string? FileName(SaveFile sav)
    {
        var game = sav.Version switch
        {
            GameVersion.R => "ruby", GameVersion.S => "sapphire", GameVersion.E => "emerald", GameVersion.FR => "firered", GameVersion.LG => "leafgreen",
            GameVersion.D => "diamond", GameVersion.P => "pearl", GameVersion.Pt => "platinum", GameVersion.HG => "heartgold", GameVersion.SS => "soulsilver",
            GameVersion.B => "black", GameVersion.W => "white", GameVersion.B2 => "black2", GameVersion.W2 => "white2",
            GameVersion.X => "pokemonx", GameVersion.Y => "pokemony", GameVersion.OR => "omegaruby", GameVersion.AS => "alphasapphire",
            GameVersion.US => "ultrasun", GameVersion.UM => "ultramoon", _ => null,
        };
        if (game is null) return null;
        // Só os de DS têm um save por idioma.
        var language = sav.Generation is not (4 or 5) ? "" : (LanguageID)sav.Language switch
        {
            LanguageID.French => "-fr", LanguageID.Italian => "-it", LanguageID.German => "-de", LanguageID.Spanish => "-es",
            LanguageID.Japanese => "-jp", LanguageID.Korean => "-ko", _ => "",
        };
        return $"{game}{language}.sav";
    }

    /// <summary>O cloud.ini que liga o FullDex a este servidor.</summary>
    public static string CloudIni(string url, string user, string password) =>
        $"# Criado pelo PokeBank. Coloque na pasta settings do FullDex. Tem a sua senha: não compartilhe.\nprovider=webdav\nwebdav_url={url}\nwebdav_user={user}\nwebdav_password={password}\n";
}
