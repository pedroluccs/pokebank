using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;
using PKHeX.Core;

namespace PokeBank.Engine;

/// <summary>
/// AES-128 e MD5 em C#, porque o .NET não os oferece no navegador. O PKHeX usa AES nos saves de Sun até
/// Ultra Moon e MD5 nos de Brilliant Diamond e Shining Pearl. Servem para o formato do save, não para segredos.
/// </summary>
public static class BrowserCrypto
{
    public static void Install()
    {
        RuntimeCryptographyProvider.Aes = new Aes();
        RuntimeCryptographyProvider.Md5 = new Md5();
    }

    public sealed class Md5 : IMd5Provider
    {
        private static readonly uint[] K = [.. Enumerable.Range(1, 64).Select(i => (uint)(long)(Math.Abs(Math.Sin(i)) * 4294967296.0))];
        private static readonly int[] Turn = [7, 12, 17, 22, 5, 9, 14, 20, 4, 11, 16, 23, 6, 10, 15, 21];

        public void HashData(ReadOnlySpan<byte> source, Span<byte> destination)
        {
            Span<uint> state = [0x67452301, 0xefcdab89, 0x98badcfe, 0x10325476];
            var whole = source.Length & ~63;
            for (var i = 0; i < whole; i += 64) Block(source.Slice(i, 64), state);
            var left = source.Length - whole;
            Span<byte> tail = stackalloc byte[left < 56 ? 64 : 128];
            tail.Clear();
            source[whole..].CopyTo(tail);
            tail[left] = 0x80;
            BinaryPrimitives.WriteUInt64LittleEndian(tail[^8..], (ulong)source.Length * 8);
            for (var i = 0; i < tail.Length; i += 64) Block(tail.Slice(i, 64), state);
            for (var i = 0; i < 4; i++) BinaryPrimitives.WriteUInt32LittleEndian(destination[(i * 4)..], state[i]);
        }

        private static void Block(ReadOnlySpan<byte> data, Span<uint> state)
        {
            var (a, b, c, d) = (state[0], state[1], state[2], state[3]);
            for (var i = 0; i < 64; i++)
            {
                var (f, g) = (i / 16) switch
                {
                    0 => ((b & c) | (~b & d), i),
                    1 => ((d & b) | (~d & c), (5 * i + 1) & 15),
                    2 => (b ^ c ^ d, (3 * i + 5) & 15),
                    _ => (c ^ (b | ~d), (7 * i) & 15),
                };
                f = unchecked(f + a + K[i] + BinaryPrimitives.ReadUInt32LittleEndian(data[(g * 4)..]));
                (a, d, c, b) = (d, c, b, unchecked(b + BitOperations.RotateLeft(f, Turn[i / 16 * 4 + i % 4])));
            }
            unchecked { state[0] += a; state[1] += b; state[2] += c; state[3] += d; }
        }
    }

    public sealed class Aes : IAesCryptographyProvider
    {
        public IAesCryptographyProvider.IAes Create(byte[] key, CipherMode mode, PaddingMode padding, byte[]? iv = null) =>
            padding == PaddingMode.None && key.Length == 16 ? new Session(key, iv) : throw new NotSupportedException();

        private static readonly byte[] S = Box();
        private static readonly byte[] Back = Reverse(S);

        private static byte[] Box()
        {
            var box = new byte[256];
            byte p = 1, q = 1;
            do
            {
                p = (byte)(p ^ Twice(p));
                q ^= (byte)(q << 1);
                q ^= (byte)(q << 2);
                q ^= (byte)(q << 4);
                if ((q & 0x80) != 0) q ^= 0x09;
                box[p] = (byte)(q ^ Turn(q, 1) ^ Turn(q, 2) ^ Turn(q, 3) ^ Turn(q, 4) ^ 0x63);
            } while (p != 1);
            box[0] = 0x63;
            return box;
        }

        private static byte[] Reverse(byte[] box)
        {
            var back = new byte[256];
            for (var i = 0; i < 256; i++) back[box[i]] = (byte)i;
            return back;
        }

        private static byte Turn(byte b, int n) => (byte)((b << n) | (b >> (8 - n)));
        private static byte Twice(byte b) => (byte)((b << 1) ^ ((b & 0x80) != 0 ? 0x1b : 0));

        private sealed class Session : IAesCryptographyProvider.IAes
        {
            private readonly byte[] _keys = new byte[176];
            private readonly byte[] _iv;

            public Session(byte[] key, byte[]? iv)
            {
                _iv = iv ?? new byte[16];
                key.CopyTo(_keys, 0);
                byte round = 1;
                Span<byte> t = stackalloc byte[4];
                for (var i = 16; i < 176; i += 4)
                {
                    _keys.AsSpan(i - 4, 4).CopyTo(t);
                    if (i % 16 == 0)
                    {
                        (t[0], t[1], t[2], t[3]) = ((byte)(S[t[1]] ^ round), S[t[2]], S[t[3]], S[t[0]]);
                        round = Twice(round);
                    }
                    for (var j = 0; j < 4; j++) _keys[i + j] = (byte)(_keys[i - 16 + j] ^ t[j]);
                }
            }

            public void EncryptEcb(ReadOnlySpan<byte> plaintext, Span<byte> destination)
            {
                plaintext.CopyTo(destination);
                for (var i = 0; i < plaintext.Length; i += 16) Encrypt(destination.Slice(i, 16));
            }

            public void DecryptEcb(ReadOnlySpan<byte> ciphertext, Span<byte> destination)
            {
                ciphertext.CopyTo(destination);
                for (var i = 0; i < ciphertext.Length; i += 16) Decrypt(destination.Slice(i, 16));
            }

            public void EncryptCbc(ReadOnlySpan<byte> plaintext, Span<byte> destination)
            {
                Span<byte> last = stackalloc byte[16];
                _iv.CopyTo(last);
                plaintext.CopyTo(destination);
                for (var i = 0; i < plaintext.Length; i += 16)
                {
                    var block = destination.Slice(i, 16);
                    Xor(block, last);
                    Encrypt(block);
                    block.CopyTo(last);
                }
            }

            public void DecryptCbc(ReadOnlySpan<byte> ciphertext, Span<byte> destination)
            {
                Span<byte> last = stackalloc byte[16], now = stackalloc byte[16];
                _iv.CopyTo(last);
                ciphertext.CopyTo(destination);
                for (var i = 0; i < ciphertext.Length; i += 16)
                {
                    var block = destination.Slice(i, 16);
                    block.CopyTo(now);
                    Decrypt(block);
                    Xor(block, last);
                    now.CopyTo(last);
                }
            }

            private static void Xor(Span<byte> a, ReadOnlySpan<byte> b) { for (var i = 0; i < 16; i++) a[i] ^= b[i]; }

            private void Encrypt(Span<byte> s)
            {
                Span<byte> t = stackalloc byte[16];
                Xor(s, _keys);
                for (var round = 1; round <= 10; round++)
                {
                    for (var i = 0; i < 16; i++) t[i] = S[s[(i + i % 4 * 4) % 16]];
                    if (round < 10)
                        for (var c = 0; c < 16; c += 4)
                        {
                            var (w, x, y, z) = (t[c], t[c + 1], t[c + 2], t[c + 3]);
                            var all = (byte)(w ^ x ^ y ^ z);
                            t[c] ^= (byte)(all ^ Twice((byte)(w ^ x)));
                            t[c + 1] ^= (byte)(all ^ Twice((byte)(x ^ y)));
                            t[c + 2] ^= (byte)(all ^ Twice((byte)(y ^ z)));
                            t[c + 3] ^= (byte)(all ^ Twice((byte)(z ^ w)));
                        }
                    t.CopyTo(s);
                    Xor(s, _keys.AsSpan(round * 16));
                }
            }

            private void Decrypt(Span<byte> s)
            {
                Span<byte> t = stackalloc byte[16];
                for (var round = 10; round >= 1; round--)
                {
                    Xor(s, _keys.AsSpan(round * 16));
                    if (round < 10)
                        for (var c = 0; c < 16; c += 4)
                        {
                            var (w, x, y, z) = (s[c], s[c + 1], s[c + 2], s[c + 3]);
                            // Desfazer a mistura é misturar de novo depois deste ajuste.
                            byte u = Twice(Twice((byte)(w ^ y))), v = Twice(Twice((byte)(x ^ z)));
                            (w, x, y, z) = ((byte)(w ^ u), (byte)(x ^ v), (byte)(y ^ u), (byte)(z ^ v));
                            var all = (byte)(w ^ x ^ y ^ z);
                            s[c] = (byte)(w ^ all ^ Twice((byte)(w ^ x)));
                            s[c + 1] = (byte)(x ^ all ^ Twice((byte)(x ^ y)));
                            s[c + 2] = (byte)(y ^ all ^ Twice((byte)(y ^ z)));
                            s[c + 3] = (byte)(z ^ all ^ Twice((byte)(z ^ w)));
                        }
                    for (var i = 0; i < 16; i++) t[(i + i % 4 * 4) % 16] = Back[s[i]];
                    t.CopyTo(s);
                }
                Xor(s, _keys);
            }

            public void Dispose() { }
        }
    }
}
