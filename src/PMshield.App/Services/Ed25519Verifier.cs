using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;

namespace PMshield.App.Services;

/// <summary>
/// Xác minh chữ ký Ed25519 (RFC 8032) bằng C# thuần để kiểm tra mã kích hoạt PM1-.
/// Chỉ cần xác minh (không tạo khóa, không ký) và phải cho cùng kết quả với node:crypto của bản Electron.
/// </summary>
internal static class Ed25519Verifier
{
    private static readonly BigInteger P = BigInteger.Pow(2, 255) - 19;
    private static readonly BigInteger L = BigInteger.Pow(2, 252) +
        BigInteger.Parse("27742317777372353535851937790883648493", CultureInfo.InvariantCulture);
    private static readonly BigInteger D = Mod(-121665 * Inverse(121666));
    private static readonly BigInteger TwoD = Mod(2 * D);
    private static readonly BigInteger SqrtMinusOne = BigInteger.ModPow(2, (P - 1) / 4, P);

    private static readonly Point BasePoint = DecodeBasePoint();

    public static bool Verify(ReadOnlySpan<byte> publicKey, ReadOnlySpan<byte> message, ReadOnlySpan<byte> signature)
    {
        if (publicKey.Length != 32 || signature.Length != 64) return false;

        if (!TryDecodePoint(publicKey, out Point a)) return false;
        if (!TryDecodePoint(signature[..32], out Point r)) return false;

        BigInteger s = new BigInteger(signature[32..], isUnsigned: true, isBigEndian: false);
        if (s >= L) return false;

        // k = SHA-512(R || A || M) mod L
        byte[] hashInput = new byte[64 + message.Length];
        signature[..32].CopyTo(hashInput);
        publicKey.CopyTo(hashInput.AsSpan(32));
        message.CopyTo(hashInput.AsSpan(64));
        byte[] digest = SHA512.HashData(hashInput);
        BigInteger k = new BigInteger(digest, isUnsigned: true, isBigEndian: false) % L;

        // Kiểm tra [S]B = R + [k]A (đồng nhất trong tọa độ xạ ảnh).
        Point left = Multiply(s, BasePoint);
        Point right = Add(r, Multiply(k, a));
        return PointEquals(left, right);
    }

    private static Point DecodeBasePoint()
    {
        byte[] encoded = Convert.FromHexString(
            "5866666666666666666666666666666666666666666666666666666666666666");
        if (!TryDecodePoint(encoded, out Point point))
        {
            throw new InvalidOperationException("Không khởi tạo được điểm cơ sở Ed25519.");
        }
        return point;
    }

    private static bool TryDecodePoint(ReadOnlySpan<byte> encoded, out Point point)
    {
        point = default;
        if (encoded.Length != 32) return false;

        int sign = (encoded[31] >> 7) & 1;
        Span<byte> yBytes = stackalloc byte[32];
        encoded.CopyTo(yBytes);
        yBytes[31] &= 0x7F;

        BigInteger y = new BigInteger(yBytes, isUnsigned: true, isBigEndian: false);
        if (y >= P) return false;

        BigInteger y2 = Mod(y * y);
        BigInteger u = Mod(y2 - 1);
        BigInteger v = Mod(D * y2 + 1);
        if (v.IsZero) return false;

        // x^2 = (y^2 - 1) / (d*y^2 + 1); p ≡ 5 (mod 8) nên dùng căn bậc hai theo RFC 8032.
        BigInteger x2 = Mod(u * BigInteger.ModPow(v, P - 2, P));
        BigInteger x = BigInteger.ModPow(x2, (P + 3) / 8, P);
        if (Mod(x * x) != x2)
        {
            x = Mod(x * SqrtMinusOne);
            if (Mod(x * x) != x2) return false;
        }

        if (x.IsZero && sign == 1) return false;
        if ((int)(x & 1) != sign) x = P - x;

        point = new Point(x, y, BigInteger.One, Mod(x * y));
        return true;
    }

    private static BigInteger Mod(BigInteger value)
    {
        BigInteger result = value % P;
        return result.Sign < 0 ? result + P : result;
    }

    private static BigInteger Inverse(BigInteger value) => BigInteger.ModPow(Mod(value), P - 2, P);

    private static Point Add(Point p, Point q)
    {
        // Công thức cộng đầy đủ trên đường cong twisted Edwards -x^2 + y^2 = 1 + d*x^2*y^2.
        BigInteger a = Mod((p.Y - p.X) * (q.Y - q.X));
        BigInteger b = Mod((p.Y + p.X) * (q.Y + q.X));
        BigInteger c = Mod(TwoD * p.T * q.T);
        BigInteger d = Mod(2 * p.Z * q.Z);
        BigInteger e = Mod(b - a);
        BigInteger f = Mod(d - c);
        BigInteger g = Mod(d + c);
        BigInteger h = Mod(b + a);
        return new Point(Mod(e * f), Mod(g * h), Mod(f * g), Mod(e * h));
    }

    private static Point Multiply(BigInteger scalar, Point point)
    {
        Point result = new(BigInteger.Zero, BigInteger.One, BigInteger.One, BigInteger.Zero);
        Point addend = point;
        BigInteger remaining = scalar;
        while (remaining > 0)
        {
            if (!remaining.IsEven) result = Add(result, addend);
            addend = Add(addend, addend);
            remaining >>= 1;
        }
        return result;
    }

    private static bool PointEquals(Point p, Point q)
    {
        if (p.Z.IsZero || q.Z.IsZero) return false;
        return Mod(p.X * q.Z - q.X * p.Z).IsZero && Mod(p.Y * q.Z - q.Y * p.Z).IsZero;
    }

    private readonly record struct Point(BigInteger X, BigInteger Y, BigInteger Z, BigInteger T);
}
