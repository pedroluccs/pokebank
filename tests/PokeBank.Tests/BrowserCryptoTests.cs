using System.Security.Cryptography;
using PokeBank.Engine;

namespace PokeBank.Tests;

public class BrowserCryptoTests
{
    [Fact]
    public void Md5MatchesDotNet()
    {
        for (var size = 0; size < 300; size++)
        {
            var data = RandomNumberGenerator.GetBytes(size);
            var hash = new byte[16];
            new BrowserCrypto.Md5().HashData(data, hash);
            Assert.Equal(MD5.HashData(data), hash);
        }
    }

    [Fact]
    public void AesMatchesDotNet()
    {
        for (var i = 0; i < 100; i++)
        {
            byte[] key = RandomNumberGenerator.GetBytes(16), iv = RandomNumberGenerator.GetBytes(16), plain = RandomNumberGenerator.GetBytes(16 * (1 + i % 9));
            using var real = Aes.Create();
            real.Key = key;
            using var mine = new BrowserCrypto.Aes().Create(key, CipherMode.CBC, PaddingMode.None, iv);
            var made = new byte[plain.Length];
            mine.EncryptEcb(plain, made);
            Assert.Equal(real.EncryptEcb(plain, PaddingMode.None), made);
            mine.DecryptEcb(plain, made);
            Assert.Equal(real.DecryptEcb(plain, PaddingMode.None), made);
            mine.EncryptCbc(plain, made);
            Assert.Equal(real.EncryptCbc(plain, iv, PaddingMode.None), made);
            mine.DecryptCbc(plain, made);
            Assert.Equal(real.DecryptCbc(plain, iv, PaddingMode.None), made);
        }
    }
}
