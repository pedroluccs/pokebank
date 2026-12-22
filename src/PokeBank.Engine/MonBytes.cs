using PKHeX.Core;

namespace PokeBank.Engine;

/// <summary>
/// Guarda e relê um Pokémon junto com o nome do formato. Só os bytes são ambíguos: PK6/PK7,
/// PK8/PB8 e PK9/PA9 têm o mesmo tamanho.
/// </summary>
public static class MonBytes
{
    private static readonly Dictionary<string, Func<byte[], PKM>> Direct = new(StringComparer.OrdinalIgnoreCase)
    {
        [nameof(PK3)] = b => new PK3(b), [nameof(CK3)] = b => new CK3(b), [nameof(XK3)] = b => new XK3(b),
        [nameof(PK4)] = b => new PK4(b), [nameof(BK4)] = b => new BK4(b), [nameof(RK4)] = b => new RK4(b),
        [nameof(PK5)] = b => new PK5(b), [nameof(PK6)] = b => new PK6(b), [nameof(PK7)] = b => new PK7(b),
        [nameof(PB7)] = b => new PB7(b), [nameof(PK8)] = b => new PK8(b), [nameof(PB8)] = b => new PB8(b),
        [nameof(PA8)] = b => new PA8(b), [nameof(PK9)] = b => new PK9(b), [nameof(PA9)] = b => new PA9(b),
    };

    public static string FormatOf(PKM pk) => pk.GetType().Name;

    /// <summary>Bytes de arquivo .pk* (descriptografados, com dados de equipe).</summary>
    public static byte[] Write(PKM pk)
    {
        switch (pk)
        {
            case PK1 pk1: return PokeList1.WrapSingle(pk1);
            case PK2 pk2: return PokeList2.WrapSingle(pk2);
        }
        var data = new byte[pk.SIZE_PARTY];
        pk.WriteDecryptedDataParty(data);
        return data;
    }

    public static PKM? Read(byte[] data, string? format = null, EntityContext prefer = EntityContext.None)
    {
        var name = format?.Trim().TrimStart('.');
        if (name is { Length: > 0 } && Direct.TryGetValue(name, out var create)) return create([.. data]);
        return EntityFormat.GetFromBytes(data.ToArray(), prefer);
    }
}
