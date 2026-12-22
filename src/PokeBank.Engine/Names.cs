using PKHeX.Core;

namespace PokeBank.Engine;

/// <summary>Nomes de exibição. Os jogos não têm português, então os termos ficam em inglês.</summary>
public static class Names
{
    public static readonly GameStrings Strings = GameInfo.GetStrings("en");

    public static string Species(int id) => At(Strings.specieslist, id);
    public static string Move(int id) => At(Strings.movelist, id);
    public static string Ability(int id) => At(Strings.abilitylist, id);
    public static string Ball(int id) => At(Strings.balllist, id);
    public static string Nature(Nature id) => At(Strings.natures, (int)id);
    public static string Type(int id) => At(Strings.types, id);

    public static string Item(PKM pk) => At(Strings.GetItemStrings(pk.Context, pk.Version), pk.HeldItem);

    public static string Game(GameVersion version) =>
        GameInfo.GetVersionName(version) is { Length: > 0 } name ? name : version.ToString();

    public static string Game(SaveFile sav) => Game(sav.Version);

    public static string Form(PKM pk)
    {
        if (pk.Form == 0) return "";
        return FormConverter.GetStringFromForm(pk.Species, pk.Form, Strings, pk.Context) ?? "";
    }

    public static string Location(PKM pk, bool egg) =>
        CommonEdits.GetLocationString(pk, egg) is { Length: > 0 } name ? name : "-";

    /// <summary>Os tipos do Pokémon na numeração atual (os jogos de GB usavam outra).</summary>
    public static IEnumerable<int> Types(PKM pk)
    {
        var info = pk.PersonalInfo;
        return new[] { info.Type1, info.Type2 }.Select(t => (int)((MoveType)t).GetMoveTypeGeneration(pk.Format)).Distinct();
    }

    public static int MoveType(ushort move, EntityContext context) => MoveInfo.GetType(move, context);

    private static string At(string[] list, int index) =>
        (uint)index < (uint)list.Length ? list[index] : $"#{index}";
}
