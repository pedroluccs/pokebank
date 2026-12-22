using System.Text.Json;

namespace PokeBank.UI.Data;

/// <summary>Uma linha do banco local, e também da nuvem. O conteúdo é JSON; quem grava por último vence.</summary>
public sealed class Rec
{
    /// <summary>"tipo:id", por exemplo "mon:3f2a...".</summary>
    public string Key { get; set; } = "";
    public string Data { get; set; } = "";
    public long UpdatedAt { get; set; }
    public bool Deleted { get; set; }
    /// <summary>Ainda não enviado para a nuvem.</summary>
    public bool Dirty { get; set; }

    public static Rec Of<T>(string key, T doc) => new() { Key = key, Data = JsonSerializer.Serialize(doc), UpdatedAt = Now, Dirty = true };
    public static Rec Gone(string key) => new() { Key = key, UpdatedAt = Now, Deleted = true, Dirty = true };
    public T Read<T>() => JsonSerializer.Deserialize<T>(Data)!;

    public static long Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
}

public sealed class SaveDoc
{
    public string Name { get; set; } = "";
    public string FileName { get; set; } = "";
    public int Version { get; set; }
    public int Generation { get; set; }
    public string Trainer { get; set; } = "";
    public string TrainerId { get; set; } = "";
    public string PlayTime { get; set; } = "";
    public int Count { get; set; }
    /// <summary>Espécies no save; negativo quando há um shiny dela.</summary>
    public int[] Owned { get; set; } = [];
    public byte[] Bytes { get; set; } = [];
}

public sealed class MonDoc
{
    public string Box { get; set; } = "";
    public int Slot { get; set; }
    public string Format { get; set; } = "";
    public string From { get; set; } = "";
    public byte[] Bytes { get; set; } = [];
}

public sealed class BoxDoc
{
    public string Name { get; set; } = "";
    public long Order { get; set; }
}

public sealed class BackupInfo
{
    public int Id { get; set; }
    public long At { get; set; }
    public string Reason { get; set; } = "";
}
