using System.Globalization;
using PKHeX.Core;
using PokeBank.Engine;

namespace PokeBank.UI.Data;

/// <summary>Baixa os conjuntos do Smogon quando são pedidos e guarda no aparelho, para funcionar sem internet depois.</summary>
public sealed class Builds(BrowserStore store)
{
    private static readonly TimeSpan Fresh = TimeSpan.FromDays(7);
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(60) };
    private readonly Dictionary<int, BuildBook> _books = [];

    public async Task<List<Build>> FindAsync(PKM pk)
    {
        foreach (var gen in BuildBook.Sources(pk).Take(4))
            if ((await BookAsync(gen)).Find(pk) is { Count: > 0 } found) return found;
        return [];
    }

    private async Task<BuildBook> BookAsync(int gen)
    {
        if (_books.TryGetValue(gen, out var book)) return book;
        // "2026-12-22|{json}"
        var saved = (await store.GetAsync($"builds{gen}"))?.Split('|', 2);
        var isFresh = saved is not null && DateTime.TryParse(saved[0], CultureInfo.InvariantCulture, out var date) && DateTime.UtcNow - date < Fresh;
        if (!isFresh)
        {
            try
            {
                var json = await _http.GetStringAsync($"https://pkmn.github.io/smogon/data/sets/gen{gen}.json");
                book = new BuildBook(gen, json); // só guarda se for legível
                await store.SetAsync($"builds{gen}", $"{DateTime.UtcNow:yyyy-MM-dd}|{json}");
                return _books[gen] = book;
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
            {
                if (saved is null) throw new InvalidOperationException("Não consegui baixar os conjuntos. Na primeira vez é preciso ter internet.");
            }
        }
        return _books[gen] = new BuildBook(gen, saved![1]);
    }
}
