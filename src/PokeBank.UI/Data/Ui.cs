using PKHeX.Core;
using PokeBank.Engine;

namespace PokeBank.UI.Data;

/// <summary>Estado da interface compartilhado entre telas: o Pokémon na mão, o painel aberto e os avisos.</summary>
public sealed class Ui(Library library)
{
    public event Action? Changed;

    /// <summary>De onde saiu o Pokémon que está "na mão".</summary>
    public Place? Held { get; private set; }
    public PKM? HeldMon { get; private set; }

    /// <summary>Pokémon com o painel de detalhes aberto.</summary>
    public Place? Selected { get; private set; }

    public (Place To, TransferPlan Plan)? Pending { get; private set; }
    public string Toast { get; private set; } = "";
    public bool ToastIsError { get; private set; }
    public bool Busy { get; private set; }
    private int _toastTurn;

    public void Hold(Place place)
    {
        (Held, HeldMon, Selected) = (place, library.Peek(place), null);
        if (HeldMon is null) Held = null;
        Changed?.Invoke();
    }

    public void LetGo() { (Held, HeldMon, Pending) = (null, null, null); Changed?.Invoke(); }
    public void Select(Place? place) { Selected = place; Changed?.Invoke(); }

    /// <summary>Toque numa posição: solta o que está na mão ou abre o que está lá.</summary>
    public Task TapAsync(Place place)
    {
        if (Held is not null) return DropAsync(place);
        Select(library.Peek(place) is null ? null : place);
        return Task.CompletedTask;
    }

    public Task DropAsync(Place to) => RunAsync(async () =>
    {
        if (Held is not { } from || HeldMon is not { } mon) return;
        if (from == to) { LetGo(); return; }
        if (to.IsBank || from.SaveId == to.SaveId)
        {
            await library.MoveAsync(from, to);
            LetGo();
            return;
        }
        if (library.Peek(to) is not null) throw new InvalidOperationException("Já tem um Pokémon aí. Solte num espaço vazio.");
        var plan = library.PlanInto(mon, library.Save(to.SaveId!)!, out var refusal) ?? throw new InvalidOperationException(refusal);
        if (plan is { Legal: true, Notes.Count: 0 })
        {
            await library.MoveAsync(from, to, plan);
            LetGo();
            Say($"{Names.Species(mon.Species)} transferido.");
        }
        else Pending = (to, plan); // mostra o que muda antes de gravar
    });

    public Task ConfirmAsync() => RunAsync(async () =>
    {
        if (Pending is not { } p || Held is not { } from) return;
        await library.MoveAsync(from, p.To, p.Plan);
        var name = Names.Species(p.Plan.Result.Species);
        LetGo();
        Say($"{name} transferido.");
    });

    /// <summary>Executa algo que pode demorar ou falhar, mostrando o andamento e o erro.</summary>
    public async Task RunAsync(Func<Task> work)
    {
        if (Busy) return;
        Busy = true;
        Changed?.Invoke();
        await Task.Delay(16); // deixa a tela pintar: no navegador o motor usa a mesma thread
        try { await work(); }
        catch (Exception e) { Say(Clean(e), true); }
        finally { Busy = false; Changed?.Invoke(); }
    }

    private static string Clean(Exception e) => e switch
    {
        InvalidOperationException or ArgumentException => e.Message,
        Microsoft.JSInterop.JSException => e.Message.Split('\n')[0],
        _ => "Algo deu errado: " + e.Message,
    };

    public void Say(string text, bool error = false)
    {
        (Toast, ToastIsError) = (text, error);
        var turn = ++_toastTurn;
        Changed?.Invoke();
        _ = Hide();
        async Task Hide()
        {
            await Task.Delay(error ? 7000 : 3000);
            if (turn != _toastTurn) return;
            Toast = "";
            Changed?.Invoke();
        }
    }
}

public static class Look
{
    /// <summary>Cor de cada jogo, usada para reconhecer o save de relance.</summary>
    public static string Color(GameVersion v) => v switch
    {
        GameVersion.RD or GameVersion.R or GameVersion.OR => "#c03a2b",
        GameVersion.FR or GameVersion.SL => "#d1492e",
        GameVersion.GN or GameVersion.LG or GameVersion.E => "#1f8a5b",
        GameVersion.BU or GameVersion.S or GameVersion.AS or GameVersion.X => "#2461b8",
        GameVersion.YW or GameVersion.GP => "#b98500",
        GameVersion.GD or GameVersion.HG => "#a87a1c",
        GameVersion.SI or GameVersion.SS or GameVersion.Pt => "#6a7687",
        GameVersion.C or GameVersion.SW => "#1d87a8",
        GameVersion.D or GameVersion.BD => "#4b76b5",
        GameVersion.P or GameVersion.SP => "#b5608f",
        GameVersion.B or GameVersion.B2 => "#3b4250",
        GameVersion.W or GameVersion.W2 => "#7b8494",
        GameVersion.Y or GameVersion.SH => "#b52d5a",
        GameVersion.SN or GameVersion.US or GameVersion.GE => "#c96a1b",
        GameVersion.MN or GameVersion.UM or GameVersion.VL => "#6b45b0",
        GameVersion.PLA => "#4a7f8c",
        GameVersion.ZA => "#2d8f6f",
        _ => "#56657a",
    };

    // Imagens do projeto PokeAPI e do Pokémon Showdown. Não ficam no repositório.
    public static string Sprite(ushort species, bool shiny) =>
        $"https://raw.githubusercontent.com/PokeAPI/sprites/master/sprites/pokemon/{(shiny ? "shiny/" : "")}{species}.png";

    public static string Sprite(PKM pk)
    {
        if (pk.IsEgg) return "https://raw.githubusercontent.com/PokeAPI/sprites/master/sprites/pokemon/egg.png";
        if (pk.Form == 0) return Sprite(pk.Species, pk.IsShiny);
        var form = Slug(ShowdownParsing.GetStringFromForm(pk.Form, Names.Strings, pk.Species, pk.Context));
        return form.Length == 0 ? Sprite(pk.Species, pk.IsShiny)
            : $"https://play.pokemonshowdown.com/sprites/gen5{(pk.IsShiny ? "-shiny" : "")}/{Slug(Names.Species(pk.Species))}-{form}.png";
    }

    private static string Slug(string? s) => string.Concat((s ?? "").ToLowerInvariant().Where(char.IsAsciiLetterOrDigit));
}
