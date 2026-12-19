#if HAS_SPAN
#nullable enable
using System;
using System.Diagnostics.CodeAnalysis;
using NBitcoin.DataEncoders;

namespace NBitcoin.Crypto
{
	/// <summary>Experimental P-521 packed66 Schnorr public key.</summary>
	public sealed class P521PublicKey : IEquatable<P521PublicKey>
	{
		public const int Size = P521Curve.Size;
		public const int SignatureSize = P521Curve.SignatureSize;
		private readonly byte[] _bytes;
		internal readonly P521Point Point;

		public P521PublicKey(ReadOnlySpan<byte> publicKey)
		{
			if (publicKey.Length != Size || !P521Curve.TryDecodePoint(publicKey, out Point))
				throw new ArgumentException("Invalid P-521 public key.", nameof(publicKey));
			_bytes = publicKey.ToArray();
		}

		internal P521PublicKey(P521Point point)
		{
			if (!P521Curve.TryToAffine(point, out var x, out var y))
				throw new InvalidOperationException("The point at infinity has no P-521 public key encoding.");
			Point = P521Point.Affine(x, y);
			_bytes = P521Curve.EncodePoint(Point);
		}

		public static bool TryCreate(ReadOnlySpan<byte> publicKey, [NotNullWhen(true)] out P521PublicKey? result)
		{
			result = publicKey.Length == Size && P521Curve.TryDecodePoint(publicKey, out P521Point point)
				? new P521PublicKey(point)
				: null;
			return result is not null;
		}

		public static P521PublicKey Parse(string hex)
		{
			byte[] bytes = Encoders.Hex.DecodeData(hex);
			return new P521PublicKey(bytes);
		}

		public byte[] ToBytes() => (byte[])_bytes.Clone();

		public bool Verify(ReadOnlySpan<byte> message, ReadOnlySpan<byte> signature) =>
			P521Curve.Verify(message.ToArray(), _bytes, signature);

		public bool Equals(P521PublicKey? other) =>
			other is not null && System.MemoryExtensions.SequenceEqual(_bytes.AsSpan(), other._bytes.AsSpan());

		public override bool Equals(object? obj) => obj is P521PublicKey other && Equals(other);

		public override int GetHashCode()
		{
			var hash = new HashCode();
			foreach (byte value in _bytes)
				hash.Add(value);
			return hash.ToHashCode();
		}
	}
}
#endif
