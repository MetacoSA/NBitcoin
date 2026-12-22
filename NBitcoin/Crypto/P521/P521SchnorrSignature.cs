#if HAS_SPAN
#nullable enable
using System;
using System.Diagnostics.CodeAnalysis;
using NBitcoin.DataEncoders;

namespace NBitcoin.Crypto
{
	/// <summary>Experimental 132-byte P-521 packed66 Schnorr signature.</summary>
	public sealed class P521SchnorrSignature
	{
		public const int Size = P521Curve.SignatureSize;
		private readonly byte[] _bytes;

		public P521SchnorrSignature(ReadOnlySpan<byte> signature)
		{
			if (!TryParse(signature, out var parsed))
				throw new ArgumentException("Invalid P-521 Schnorr signature.", nameof(signature));
			_bytes = parsed._bytes;
		}

		private P521SchnorrSignature(byte[] signature)
		{
			_bytes = signature;
		}

		public static P521SchnorrSignature Parse(string hex) => new(Encoders.Hex.DecodeData(hex));

		public static bool TryParse(ReadOnlySpan<byte> bytes, [NotNullWhen(true)] out P521SchnorrSignature? result)
		{
			result = null;
			if (bytes.Length != Size)
				return false;
			if (!P521Curve.TryDecodePoint(bytes.Slice(0, P521Curve.Size), out _))
				return false;
			System.Numerics.BigInteger s = P521Curve.FromBigEndian(bytes.Slice(P521Curve.Size, P521Curve.Size));
			if (s >= P521Curve.N)
				return false;
			result = new P521SchnorrSignature(bytes.ToArray());
			return true;
		}

		public byte[] ToBytes() => (byte[])_bytes.Clone();
	}
}
#endif
