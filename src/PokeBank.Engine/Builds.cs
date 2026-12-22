using System.Globalization;
using System.Text;
using System.Text.Json;
using PKHeX.Core;

namespace PokeBank.Engine;

/// <summary>Um conjunto recomendado. Cada lista vem em ordem de preferência.</summary>
public sealed record Build(int Gen, string Tier, string Name, string[][] Moves, string[] Abilities, string[] Items,
    string[] Natures, int[] EVs, int? SpeedIV, string[] Tera);

/// <summary>
/// Conjuntos do Smogon no formato de https://data.pkmn.cc. O conteúdo é do Smogon e de quem o escreve,
/// por isso é baixado na hora e não fica no repositório.
/// </summary>
public sealed class BuildBook
{
    private const int MaxBuilds = 8;
    private static readonly string[] StatKeys = ["hp", "atk", "def", "spe", "spa", "spd"]; // ordem do PKHeX

    // Só regras parecidas com o jogo de verdade. Hackmons, STABmons e outras variações ficam de fora.
    private static readonly string[] Tiers = ["ou", "ubers", "uu", "ru", "nu", "pu", "zu", "battlestadiumsingles", "battlespotsingles",
        "doublesou", "vgc", "nationaldex", "nationaldexubers", "nationaldexuu", "nationaldexru", "battlestadiumdoubles", "battlespotdoubles",
        "monotype", "nationaldexmonotype", "1v1", "nfe", "lc"];

    private readonly int _gen;
    private readonly Dictionary<string, JsonElement> _species = [];

    public BuildBook(int gen, string json)
    {
        _gen = gen;
        foreach (var p in JsonDocument.Parse(json).RootElement.EnumerateObject()) _species[Key(p.Name)] = p.Value;
    }

    public IEnumerable<string> Species => _species.Keys;

    /// <summary>Gerações a consultar, da mais adequada para a menos. Só passe à seguinte se não achar nada.</summary>
    public static IEnumerable<int> Sources(PKM pk)
    {
        var gen = pk.Context.Generation;
        return Enumerable.Range(1, 9).OrderBy(g => Math.Abs(g - gen)).ThenByDescending(g => g);
    }

    /// <summary>Conjuntos do próprio Pokémon ou, se não houver, da evolução dele.</summary>
    public List<Build> Find(PKM pk)
    {
        var own = Read(pk.Species, pk.Form, pk.Context);
        if (own.Count > 0) return own;
        foreach (var (species, form) in EvolutionTree.GetEvolutionTree(pk.Context).Forward.GetEvolutions(pk.Species, pk.Form))
            if (Read(species, form, pk.Context) is { Count: > 0 } evolved) return evolved;
        return [];
    }

    private List<Build> Read(ushort species, byte form, EntityContext context)
    {
        var name = Names.Species(species);
        var shown = ShowdownParsing.GetShowdownFormName(species, ShowdownParsing.GetStringFromForm(form, Names.Strings, species, context));
        if (!_species.TryGetValue(Key(name + shown), out var tiers) && !_species.TryGetValue(Key(name), out tiers)) return [];
        return tiers.EnumerateObject()
            .Select(t => (Rank: Rank(t.Name, context), Tier: t))
            .Where(t => t.Rank >= 0).OrderBy(t => t.Rank).ThenByDescending(t => t.Tier.Name, StringComparer.Ordinal)
            .SelectMany(t => t.Tier.Value.EnumerateObject().Select(s => Parse(t.Tier.Name, s)))
            .Take(MaxBuilds).ToList();
    }

    private static int Rank(string tier, EntityContext context)
    {
        if (tier == "bdspou") return context == EntityContext.Gen8b ? 0 : -1;
        if (tier == "letsgoou") return context == EntityContext.Gen7b ? 0 : -1;
        var i = Array.IndexOf(Tiers, tier.StartsWith("vgc") ? "vgc" : tier);
        return i < 0 ? -1 : i + 1;
    }

    private Build Parse(string tier, JsonProperty set)
    {
        var s = set.Value;
        var evs = new int[6];
        if (First(s, "evs") is { } e)
            for (var i = 0; i < 6; i++) evs[i] = e.TryGetProperty(StatKeys[i], out var v) ? v.GetInt32() : 0;
        // Só a velocidade baixa importa (Trick Room). Ataque 0 é detalhe de torneio e pareceria defeito aqui.
        int? speed = First(s, "ivs") is { } iv && iv.TryGetProperty("spe", out var spe) && spe.GetInt32() < 15 ? spe.GetInt32() : null;
        return new(_gen, Label(tier), set.Name, s.GetProperty("moves").EnumerateArray().Select(Many).ToArray(),
            List(s, "ability"), List(s, "item"), List(s, "nature"), evs, speed, List(s, "teratypes"));
    }

    private static string Label(string tier) => tier switch
    {
        "doublesou" => "Duplas OU", "battlestadiumsingles" => "Battle Stadium", "battlespotsingles" => "Battle Spot",
        "battlestadiumdoubles" => "Battle Stadium duplas", "battlespotdoubles" => "Battle Spot duplas",
        "bdspou" => "BDSP OU", "letsgoou" => "Let's Go OU", "monotype" => "Monotype", "ubers" => "Ubers",
        _ when tier.StartsWith("vgc") => "VGC " + tier[3..],
        _ when tier.StartsWith("nationaldex") => $"National Dex {tier[11..].ToUpperInvariant()}".TrimEnd(),
        _ => tier.ToUpperInvariant(),
    };

    private static JsonElement? First(JsonElement s, string name) =>
        !s.TryGetProperty(name, out var v) ? null : v.ValueKind != JsonValueKind.Array ? v : v.GetArrayLength() > 0 ? v[0] : null;

    private static string[] List(JsonElement s, string name) => s.TryGetProperty(name, out var v) ? Many(v) : [];

    private static string[] Many(JsonElement v) => v.ValueKind == JsonValueKind.Array
        ? v.EnumerateArray().Select(x => x.GetString()!).ToArray() : [v.GetString()!];

    /// <summary>"Farfetch’d", "Farfetch'd" e "farfetchd" viram a mesma chave.</summary>
    internal static string Key(string? name)
    {
        if (name is null) return ""; // as listas de nomes têm buracos
        var sb = new StringBuilder(name.Length);
        foreach (var c in name.Normalize(NormalizationForm.FormD))
        {
            if (c == '♀') sb.Append('f');
            else if (c == '♂') sb.Append('m');
            else if (char.IsAsciiLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
        }
        return sb.ToString();
    }
}
