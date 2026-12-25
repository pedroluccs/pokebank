using PKHeX.Core;
using PokeBank.Engine;

namespace PokeBank.Tests;

public class FullDexTests
{
    [Theory]
    [InlineData("a", "a", "a", DexStep.Same)]
    [InlineData("a", "", "a", DexStep.Same)]
    [InlineData("a", "a", "b", DexStep.Pull)]
    [InlineData("b", "a", "a", DexStep.Push)]
    [InlineData("b", "a", "c", DexStep.Conflict)]
    [InlineData("b", "", "c", DexStep.Conflict)] // nunca comparados: ninguém ganha sozinho
    public void OnlyOneSideWinsAlone(string here, string last, string cloud, DexStep step) => Assert.Equal(step, FullDex.Decide(here, last, cloud));

    [Fact]
    public void HashIsTheOneFullDexUses()
    {
        // Valores do CloudSaves::Hash original, compilado do código do FullDex.
        Assert.Equal("fnv64-14650fb0739d0383-0", FullDex.Hash([]));
        Assert.Equal("fnv64-68f404bf1429b02b-1000", FullDex.Hash([.. Enumerable.Range(0, 1000).Select(i => (byte)(i * 7))]));
    }

    [Theory]
    [InlineData(GameVersion.E, "emerald.sav")]
    [InlineData(GameVersion.Pt, "platinum.sav")]
    [InlineData(GameVersion.SS, "soulsilver.sav")]
    [InlineData(GameVersion.W2, "white2.sav")]
    [InlineData(GameVersion.AS, "alphasapphire.sav")]
    [InlineData(GameVersion.VL, null)]
    public void NamesFollowFullDex(GameVersion version, string? name) => Assert.Equal(name, FullDex.FileName(SaveSession.Blank(version).Save));
}
