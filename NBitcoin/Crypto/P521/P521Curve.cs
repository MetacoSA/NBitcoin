#if HAS_SPAN
#nullable enable
using System;
using System.Security.Cryptography;
using System.Text;
using NBitcoin.DataEncoders;

namespace NBitcoin.Crypto
{
	internal readonly struct P521Point
	{
		internal readonly System.Numerics.BigInteger X;
		internal readonly System.Numerics.BigInteger Y;
		internal readonly System.Numerics.BigInteger Z;

		internal P521Point(System.Numerics.BigInteger x, System.Numerics.BigInteger y, System.Numerics.BigInteger z)
		{
			X = x;
			Y = y;
			Z = z;
		}

		internal static P521Point Infinity => new(System.Numerics.BigInteger.Zero, System.Numerics.BigInteger.One, System.Numerics.BigInteger.Zero);
		internal bool IsInfinity => Z.IsZero;
		internal static P521Point Affine(System.Numerics.BigInteger x, System.Numerics.BigInteger y) =>
			new(x, y, System.Numerics.BigInteger.One);
	}

	internal static class P521Curve
	{
		internal const int Size = 66;
		internal const int SignatureSize = 132;
		internal const int HdKeySize = 130;
		internal const int HdIdSize = 32;

		internal static readonly System.Numerics.BigInteger P = (System.Numerics.BigInteger.One << 521) - System.Numerics.BigInteger.One;
		internal static readonly System.Numerics.BigInteger N = ParseBigEndian(
			"01FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFA51868783BF2F966B7FCC0148F709A5D03BB5C9B8899C47AEBB6FB71E91386409");
		private static readonly System.Numerics.BigInteger B = ParseBigEndian(
			"0051953EB9618E1C9A1F929A21A0B68540EEA2DA725B99B315F3B8B489918EF109E156193951EC7E937B1652C0BD3BB1BF073573DF883D2C34F1EF451FD46B503F00");
		private static readonly System.Numerics.BigInteger GX = ParseBigEndian(
			"00C6858E06B70404E9CD9E3ECB662395B4429C648139053FB521F828AF606B4D3DBAA14B5E77EFE75928FE1DC127A2FFA8DE3348B3C1856A429BF97E7E31C2E5BD66");
		private static readonly System.Numerics.BigInteger GY = ParseBigEndian(
			"011839296A789A3BC0045C8A5FB42C7D1BD998F54449579B446817AFBD17273E662C97EE72995EF42640C550B9013FAD0761353C7086A272C24088BE94769FD16650");
		internal static readonly P521Point G = P521Point.Affine(GX, GY);

		internal static readonly byte[] AuxTag = Encoding.ASCII.GetBytes("schnorr/aux");
		internal static readonly byte[] NonceTag = Encoding.ASCII.GetBytes("schnorr/nonce");
		internal static readonly byte[] ChallengeTag = Encoding.ASCII.GetBytes("schnorr/challenge");
		internal static readonly byte[] HdMasterTag = Encoding.ASCII.GetBytes("hd/master");
		internal static readonly byte[] HdHardenedTag = Encoding.ASCII.GetBytes("hd/hardened");
		internal static readonly byte[] HdNormalTag = Encoding.ASCII.GetBytes("hd/normal");
		internal static readonly byte[] HdIdTag = Encoding.ASCII.GetBytes("hd/id");
		private static readonly byte[] ProfileTag = Encoding.ASCII.GetBytes("libp521/v4");
		private static readonly byte[] HashTag = Encoding.ASCII.GetBytes("SHAKE256");
		private static readonly System.Numerics.BigInteger FieldInverseExponent = P - 2;

		internal static byte[] Expand(int outputLength, ReadOnlySpan<byte> tag, params byte[][] parts)
		{
			if (outputLength < 0)
				throw new ArgumentOutOfRangeException(nameof(outputLength));
			var shake = new Shake256();
			shake.AbsorbFramed(ProfileTag);
			shake.AbsorbFramed(HashTag);
			shake.AbsorbFramed(tag);
			Span<byte> size = stackalloc byte[8];
			System.Buffers.Binary.BinaryPrimitives.WriteUInt64BigEndian(size, (ulong)outputLength);
			shake.Absorb(size);
			foreach (byte[] part in parts)
				shake.AbsorbFramed(part ?? Array.Empty<byte>());
			return shake.Squeeze(outputLength);
		}

		internal static System.Numerics.BigInteger HashToScalar(byte[] tag, params byte[][] parts) =>
			FromBigEndian(Expand(Size, tag, parts)) % N;

		internal static byte[] PublicKeyFromSecret(ReadOnlySpan<byte> secretKey)
		{
			if (secretKey.Length != Size)
				throw new ArgumentException("A P-521 secret key must have 66 bytes.", nameof(secretKey));
			System.Numerics.BigInteger d = FromBigEndian(secretKey);
			if (d.IsZero || d >= N)
				throw new ArgumentException("The P-521 secret key is outside the curve order.", nameof(secretKey));
			return EncodePoint(ScalarMultiply(d, G));
		}

		internal static byte[] Sign(byte[] message, ReadOnlySpan<byte> secretKey, ReadOnlySpan<byte> auxRand)
		{
			if (secretKey.Length != Size)
				throw new ArgumentException("A P-521 secret key must have 66 bytes.", nameof(secretKey));
			if (auxRand.Length != 32)
				throw new ArgumentException("P-521 auxiliary randomness must have 32 bytes.", nameof(auxRand));
			System.Numerics.BigInteger d = FromBigEndian(secretKey);
			if (d.IsZero || d >= N)
				throw new ArgumentException("The P-521 secret key is outside the curve order.", nameof(secretKey));

			byte[] publicKey = EncodePoint(ScalarMultiply(d, G));
			byte[] mask = Expand(Size, AuxTag, auxRand.ToArray());
			byte[] secretBytes = ToBigEndianFixed(d, Size);
			var masked = new byte[Size];
			byte[]? scalarBytes = null;
			try
			{
				for (int i = 0; i < masked.Length; i++)
					masked[i] = (byte)(secretBytes[i] ^ mask[i]);

				System.Numerics.BigInteger k = HashToScalar(NonceTag, masked, publicKey, message);
				if (k.IsZero)
					throw new InvalidOperationException("The derived P-521 nonce is zero.");
				byte[] r = EncodePoint(ScalarMultiply(k, G));
				System.Numerics.BigInteger e = HashToScalar(ChallengeTag, r, publicKey, message);
				System.Numerics.BigInteger s = (k + e * d) % N;
				var signature = new byte[SignatureSize];
				r.CopyTo(signature, 0);
				scalarBytes = ToBigEndianFixed(s, Size);
				scalarBytes.CopyTo(signature, Size);
				if (!Verify(message, publicKey, signature))
					throw new InvalidOperationException("The P-521 signature failed verification.");
				return signature;
			}
			finally
			{
				CryptographicOperations.ZeroMemory(mask);
				CryptographicOperations.ZeroMemory(secretBytes);
				CryptographicOperations.ZeroMemory(masked);
				if (scalarBytes is not null)
					CryptographicOperations.ZeroMemory(scalarBytes);
			}
		}

		internal static bool Verify(byte[] message, ReadOnlySpan<byte> publicKey, ReadOnlySpan<byte> signature)
		{
			if (publicKey.Length != Size || signature.Length != SignatureSize)
				return false;
			if (!TryDecodePoint(publicKey, out P521Point pk) || !TryDecodePoint(signature.Slice(0, Size), out P521Point r))
				return false;
			System.Numerics.BigInteger s = FromBigEndian(signature.Slice(Size, Size));
			if (s >= N)
				return false;
			byte[] rBytes = signature.Slice(0, Size).ToArray();
			byte[] publicKeyBytes = publicKey.ToArray();
			System.Numerics.BigInteger e = HashToScalar(ChallengeTag, rBytes, publicKeyBytes, message);
			P521Point left = ScalarMultiply(s, G);
			P521Point right = AddAffine(ScalarMultiply(e, pk), r.X, r.Y);
			return Equal(left, right);
		}

		internal static bool TryDecodePoint(ReadOnlySpan<byte> encoded, out P521Point point)
		{
			point = default;
			if (encoded.Length != Size || (encoded[0] & 0x7e) != 0)
				return false;
			var xBytes = new byte[Size];
			encoded.CopyTo(xBytes);
			xBytes[0] &= 0x01;
			System.Numerics.BigInteger x = FromBigEndian(xBytes);
			if (x >= P)
				return false;
			System.Numerics.BigInteger c = Mod(x * x * x - 3 * x + B);
			System.Numerics.BigInteger y = System.Numerics.BigInteger.ModPow(c, (P + 1) >> 2, P);
			if (Mod(y * y) != c)
				return false;
			int parity = (encoded[0] & 0x80) == 0 ? 0 : 1;
			if ((int)(y & 1) != parity)
			{
				y = P - y;
				if (y == P)
					return false;
			}
			point = P521Point.Affine(x, y);
			return true;
		}

		internal static byte[] EncodePoint(P521Point point)
		{
			if (!TryToAffine(point, out System.Numerics.BigInteger x, out System.Numerics.BigInteger y))
				throw new InvalidOperationException("The point at infinity has no P-521 encoding.");
			byte[] result = ToBigEndianFixed(x, Size);
			if (!((y & 1).IsZero))
				result[0] |= 0x80;
			return result;
		}

		internal static P521Point ScalarMultiply(System.Numerics.BigInteger scalar, P521Point point)
		{
			if (scalar.Sign < 0)
				throw new ArgumentOutOfRangeException(nameof(scalar));
			if (scalar.IsZero || point.IsInfinity)
				return P521Point.Infinity;
			P521Point affine = point;
			if (!affine.Z.IsOne)
			{
				if (!TryToAffine(point, out System.Numerics.BigInteger x, out System.Numerics.BigInteger y))
					return P521Point.Infinity;
				affine = P521Point.Affine(x, y);
			}

			byte[] bytes = scalar.ToByteArray();
			int top = bytes.Length * 8 - 1;
			while (top > 0 && bytes[top / 8] == 0)
				top--;
			P521Point result = P521Point.Infinity;
			for (int bit = top; bit >= 0; bit--)
			{
				result = Double(result);
				if (((bytes[bit / 8] >> (bit % 8)) & 1) != 0)
					result = AddAffine(result, affine.X, affine.Y);
			}
			return result;
		}

		internal static P521Point AddAffine(P521Point point, System.Numerics.BigInteger x2, System.Numerics.BigInteger y2)
		{
			if (point.IsInfinity)
				return P521Point.Affine(Mod(x2), Mod(y2));
			System.Numerics.BigInteger z1z1 = Mod(point.Z * point.Z);
			System.Numerics.BigInteger u2 = Mod(x2 * z1z1);
			System.Numerics.BigInteger s2 = Mod(y2 * point.Z * z1z1);
			System.Numerics.BigInteger h = Mod(u2 - point.X);
			System.Numerics.BigInteger r = Mod(s2 - point.Y);
			if (h.IsZero)
				return r.IsZero ? Double(point) : P521Point.Infinity;
			System.Numerics.BigInteger hh = Mod(h * h);
			System.Numerics.BigInteger hhh = Mod(hh * h);
			System.Numerics.BigInteger v = Mod(point.X * hh);
			System.Numerics.BigInteger x3 = Mod(r * r - hhh - 2 * v);
			System.Numerics.BigInteger y3 = Mod(r * (v - x3) - point.Y * hhh);
			System.Numerics.BigInteger z3 = Mod(point.Z * h);
			return new P521Point(x3, y3, z3);
		}

		internal static P521Point Double(P521Point point)
		{
			if (point.IsInfinity || point.Y.IsZero)
				return P521Point.Infinity;
			System.Numerics.BigInteger delta = Mod(point.Z * point.Z);
			System.Numerics.BigInteger gamma = Mod(point.Y * point.Y);
			System.Numerics.BigInteger beta = Mod(point.X * gamma);
			System.Numerics.BigInteger alpha = Mod(3 * Mod((point.X - delta) * (point.X + delta)));
			System.Numerics.BigInteger x3 = Mod(alpha * alpha - 8 * beta);
			System.Numerics.BigInteger z3 = Mod((point.Y + point.Z) * (point.Y + point.Z) - gamma - delta);
			System.Numerics.BigInteger y3 = Mod(alpha * (4 * beta - x3) - 8 * gamma * gamma);
			return new P521Point(x3, y3, z3);
		}

		internal static bool TryToAffine(P521Point point, out System.Numerics.BigInteger x, out System.Numerics.BigInteger y)
		{
			if (point.IsInfinity)
			{
				x = System.Numerics.BigInteger.Zero;
				y = System.Numerics.BigInteger.Zero;
				return false;
			}
			System.Numerics.BigInteger zInv = System.Numerics.BigInteger.ModPow(point.Z, FieldInverseExponent, P);
			System.Numerics.BigInteger zInv2 = Mod(zInv * zInv);
			System.Numerics.BigInteger zInv3 = Mod(zInv2 * zInv);
			x = Mod(point.X * zInv2);
			y = Mod(point.Y * zInv3);
			return true;
		}

		internal static bool Equal(P521Point left, P521Point right)
		{
			if (left.IsInfinity || right.IsInfinity)
				return left.IsInfinity && right.IsInfinity;
			return TryToAffine(left, out System.Numerics.BigInteger lx, out System.Numerics.BigInteger ly) &&
				TryToAffine(right, out System.Numerics.BigInteger rx, out System.Numerics.BigInteger ry) &&
				lx == rx && ly == ry;
		}

		internal static System.Numerics.BigInteger AddScalars(System.Numerics.BigInteger left, System.Numerics.BigInteger right) =>
			(left + right) % N;

		internal static System.Numerics.BigInteger ReduceScalar(byte[] bytes) =>
			ModScalar(FromBigEndian(bytes));

		internal static byte[] ToBigEndianFixed(System.Numerics.BigInteger value, int length)
		{
			if (value.Sign < 0)
				throw new ArgumentOutOfRangeException(nameof(value));
			byte[] little = value.ToByteArray();
			int nonZero = little.Length;
			while (nonZero > 0 && little[nonZero - 1] == 0)
				nonZero--;
			if (nonZero > length)
				throw new ArgumentOutOfRangeException(nameof(value));
			var result = new byte[length];
			for (int i = 0; i < nonZero; i++)
				result[length - 1 - i] = little[i];
			return result;
		}

		internal static System.Numerics.BigInteger FromBigEndian(ReadOnlySpan<byte> bytes)
		{
			if (bytes.IsEmpty)
				return System.Numerics.BigInteger.Zero;
			var little = new byte[bytes.Length + 1];
			for (int i = 0; i < bytes.Length; i++)
				little[i] = bytes[bytes.Length - 1 - i];
			return new System.Numerics.BigInteger(little);
		}

		private static System.Numerics.BigInteger ParseBigEndian(string hex)
		{
			return FromBigEndian(Encoders.Hex.DecodeData(hex));
		}

		private static System.Numerics.BigInteger Mod(System.Numerics.BigInteger value)
		{
			value %= P;
			return value.Sign < 0 ? value + P : value;
		}

		private static System.Numerics.BigInteger ModScalar(System.Numerics.BigInteger value)
		{
			value %= N;
			return value.Sign < 0 ? value + N : value;
		}
	}
}
#endif
