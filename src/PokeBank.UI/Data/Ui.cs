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

    /// <summary>Pokémon com a janela de aperfeiçoar aberta.</summary>
    public Place? Perfecting { get; private set; }
    public void PerfectAt(Place? place) { Perfecting = place; Changed?.Invoke(); }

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

    /// <summary>Pokémon da capa, no cartucho da tela inicial.</summary>
    public static ushort Mascot(GameVersion v) => v switch
    {
        GameVersion.RD => 6, GameVersion.GN => 3, GameVersion.BU => 9, GameVersion.YW or GameVersion.GP => 25,
        GameVersion.GD or GameVersion.HG => 250, GameVersion.SI or GameVersion.SS => 249, GameVersion.C => 245,
        GameVersion.R or GameVersion.OR => 383, GameVersion.S or GameVersion.AS => 382, GameVersion.E => 384,
        GameVersion.FR => 6, GameVersion.LG => 3,
        GameVersion.D or GameVersion.BD => 483, GameVersion.P or GameVersion.SP => 484, GameVersion.Pt => 487,
        GameVersion.B => 643, GameVersion.W => 644, GameVersion.B2 or GameVersion.W2 => 646,
        GameVersion.X => 716, GameVersion.Y => 717, GameVersion.SN => 791, GameVersion.MN => 792, GameVersion.US or GameVersion.UM => 800,
        GameVersion.GE => 133, GameVersion.SW => 888, GameVersion.SH => 889, GameVersion.PLA => 493,
        GameVersion.SL => 1007, GameVersion.VL => 1008, GameVersion.ZA => 718, _ => 132,
    };

    /// <summary>Cor do plástico do cartucho de cada console.</summary>
    public static string Cartridge(EntityContext c) => c switch
    {
        EntityContext.Gen1 or EntityContext.Gen2 => "#929cab",
        EntityContext.Gen3 => "#8b7bd8",
        EntityContext.Gen4 or EntityContext.Gen5 => "#5a6478",
        EntityContext.Gen6 or EntityContext.Gen7 => "#c9d0dc",
        _ => "#d05561",
    };

    private static readonly string[] TypeColors =
    [
        "#8b8c6f", "#b3392f", "#7d72c9", "#8f3f94", "#b08a3a", "#93803a", "#7d8a1f", "#64528c", "#7d7da3",
        "#d0672a", "#4477d1", "#4f9a3c", "#b8930f", "#d14a76", "#4b9c9a", "#5a3bd1", "#5c4a3f", "#c9658a",
    ];

    /// <summary>Cor do tipo, escura o bastante para texto branco.</summary>
    public static string TypeColor(int type) => (uint)type < (uint)TypeColors.Length ? TypeColors[type] : "#4e6a9c";

    /// <summary>Ícone de um item, pelo nome em inglês. Nem todo item tem um.</summary>
    public static string Item(string name)
    {
        var slug = string.Concat(name.ToLowerInvariant().Replace('é', 'e').Replace(' ', '-').Where(c => char.IsAsciiLetterOrDigit(c) || c == '-'));
        return $"https://raw.githubusercontent.com/PokeAPI/sprites/master/sprites/items/{slug}.png";
    }

    // Os ícones de box são os do PKHeX (GPLv3), como no PKForge, lidos de uma versão fixa do repositório dele.
    private const string PkHex = "https://raw.githubusercontent.com/kwsch/PKHeX/64cacb530903be80f5048c866e042cd58bc814ba/PKHeX.Drawing.PokeSprite/Resources/img/";
    private static string Big(string stem, bool shiny) => $"{PkHex}Big%20{(shiny ? "Shiny" : "Pokemon")}%20Sprites/b_{stem}{(shiny ? "s" : "")}.png";
    // Os ícones grandes param no 905. A partir de Paldea só existem estes, e quase nenhum shiny.
    private static string Art(string stem, bool shiny) => $"{PkHex}Artwork%20{(shiny ? "Shiny" : "Pokemon")}%20Sprites/a_{stem}{(shiny ? "s" : "")}.png";
    private const ushort LastBig = 905;

    /// <summary>Endereços do ícone de box, do melhor para o último recurso.</summary>
    public static string[] Box(ushort species, bool shiny)
    {
        var stem = species == 869 ? "869-0-0" : $"{species}";
        return species <= LastBig ? [Big(stem, shiny), Sprite(species, shiny)]
            : shiny ? [Sprite(species, true), Art(stem, false)] : [Art(stem, false), Sprite(species, false)];
    }

    /// <inheritdoc cref="Box(ushort, bool)"/>
    public static string[] Box(PKM pk)
    {
        if (pk.IsEgg) return [Sprite(pk)];
        var form = pk.Species is 414 or 664 or 665 or 744 or 778 or 854 or 855 or 892 or 982 or 1012 or 1013 ? 0 : pk.Form;
        var stem = $"{pk.Species}";
        if (form != 0)
        {
            stem += $"-{form}";
            if (pk.Species == 25 && pk.Context == EntityContext.Gen6) stem += "c";
            else if (pk is { Species: 25, Form: 8 } or { Species: 133, Form: 1 }) stem += "p";
        }
        if (pk.Gender == 1 && pk.Species is (449 or 450 or 521 or 592 or 593 or 668)) stem += "f";
        if (pk.Species == 869) stem = $"869-{form}-{(pk as IFormArgument)?.FormArgument ?? 0}";
        var any = Box(pk.Species, pk.IsShiny);
        if (stem == $"{pk.Species}") return any;
        string[] own = pk.Species <= LastBig ? [Big(stem, pk.IsShiny), Art(stem, pk.IsShiny)] : [Art(stem, pk.IsShiny)];
        return [.. own, .. pk.Form != 0 ? new[] { Sprite(pk) } : [], .. any];
    }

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
