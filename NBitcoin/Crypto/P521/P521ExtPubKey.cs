#if HAS_SPAN
#nullable enable
using System;
using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;

namespace NBitcoin.Crypto
{
	/// <summary>Extended P-521 public key using the libp521/v4 HD derivation.</summary>
	public sealed class P521ExtPubKey
	{
		private const uint HardenedBit = 0x80000000u;
		private const byte Version = 0x04;
		private const byte Codec = 0x01;
		private const byte PublicKind = 0x01;
		private readonly byte[] _chainCode;
		private readonly byte[] _parentFingerprint;

		internal P521ExtPubKey(P521PublicKey publicKey, byte[] chainCode, byte depth, byte[] parentFingerprint, uint childIndex)
		{
			PubKey = publicKey;
			_chainCode = chainCode;
			Depth = depth;
			_parentFingerprint = parentFingerprint;
			ChildIndex = childIndex;
		}

		public P521PublicKey PubKey { get; }
		public byte Depth { get; }
		public uint ChildIndex { get; }
		public byte[] ChainCode => (byte[])_chainCode.Clone();
		public byte[] ParentFingerprint => (byte[])_parentFingerprint.Clone();

		public P521ExtPubKey Derive(uint index)
		{
			if (Depth == byte.MaxValue)
				throw new InvalidOperationException("P-521 extended key depth cannot exceed 255.");
			if (index >= HardenedBit)
				throw new InvalidOperationException("Cannot derive a hardened P-521 child from an extended public key.");
			byte[] indexBytes = new byte[4];
			BinaryPrimitives.WriteUInt32BigEndian(indexBytes, index);
			byte[] expanded = P521Curve.Expand(P521Curve.HdKeySize, P521Curve.HdNormalTag,
				_chainCode, PubKey.ToBytes(), indexBytes);
			try
			{
				System.Numerics.BigInteger tweak = P521Curve.ReduceScalar(expanded.AsSpan(0, P521Curve.Size).ToArray());
				P521Point childPoint = P521Curve.AddAffine(P521Curve.ScalarMultiply(tweak, P521Curve.G), PubKey.Point.X, PubKey.Point.Y);
				if (childPoint.IsInfinity)
					throw new InvalidOperationException("The derived P-521 public key is the point at infinity.");
				return new P521ExtPubKey(new P521PublicKey(childPoint),
					expanded.AsSpan(P521Curve.Size, 64).ToArray(), (byte)(Depth + 1), Fingerprint(PubKey), index);
			}
			finally
			{
				System.Security.Cryptography.CryptographicOperations.ZeroMemory(expanded);
			}
		}

		public byte[] ToBytes()
		{
			var result = new byte[146];
			P521ExtKeyCodec.WriteHeader(result, PublicKind, Depth, _parentFingerprint, ChildIndex, _chainCode, PubKey.ToBytes());
			return result;
		}

		public static P521ExtPubKey Parse(ReadOnlySpan<byte> encoded) =>
			TryParse(encoded, out P521ExtPubKey? result) ? result! : throw new FormatException("Invalid P-521 extended public key.");

		public static bool TryParse(ReadOnlySpan<byte> encoded, [NotNullWhen(true)] out P521ExtPubKey? result)
		{
			result = null;
			if (!P521ExtKeyCodec.TryParseHeader(encoded, PublicKind, out byte depth, out byte[] parentFingerprint,
				out uint childIndex, out byte[] chainCode, out byte[] keyBytes))
				return false;
			if (!P521PublicKey.TryCreate(keyBytes, out P521PublicKey? publicKey))
				return false;
			result = new P521ExtPubKey(publicKey, chainCode, depth, parentFingerprint, childIndex);
			return true;
		}

		internal static byte[] Fingerprint(P521PublicKey publicKey)
		{
			byte[] id = P521Curve.Expand(P521Curve.HdIdSize, P521Curve.HdIdTag, publicKey.ToBytes());
			return id.AsSpan(0, 4).ToArray();
		}
	}
}
#endif
