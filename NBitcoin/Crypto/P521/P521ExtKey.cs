#if HAS_SPAN
#nullable enable
using System;
using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Threading;

namespace NBitcoin.Crypto
{
	/// <summary>Extended P-521 private key using the libp521/v4 HD derivation.</summary>
	public sealed class P521ExtKey : IDisposable
	{
		private const uint HardenedBit = 0x80000000u;
		private const byte Version = 0x04;
		private const byte Codec = 0x01;
		internal const byte PrivateKind = 0x00;
		internal const byte PublicKind = 0x01;
		private const int EncodedSize = 146;
		private readonly byte[] _chainCode;
		private readonly byte[] _parentFingerprint;
		private readonly P521PrivateKey _privateKey;
		private int _disposed;

		private P521ExtKey(P521PrivateKey privateKey, byte[] chainCode, byte depth, byte[] parentFingerprint, uint childIndex)
		{
			_privateKey = privateKey;
			_chainCode = chainCode;
			Depth = depth;
			_parentFingerprint = parentFingerprint;
			ChildIndex = childIndex;
		}

		public P521PublicKey PubKey => _privateKey.PubKey;
		public byte Depth { get; }
		public uint ChildIndex { get; }
		public byte[] ChainCode => (byte[])_chainCode.Clone();
		public byte[] ParentFingerprint => (byte[])_parentFingerprint.Clone();

		public static P521ExtKey CreateFromSeed(ReadOnlySpan<byte> seed)
		{
			if (seed.Length < 32 || seed.Length > 64)
				throw new ArgumentException("A P-521 HD seed must contain 32 to 64 bytes.", nameof(seed));
			byte[] expanded = P521Curve.Expand(P521Curve.HdKeySize, P521Curve.HdMasterTag, seed.ToArray());
			byte[]? secretBytes = null;
			try
			{
				System.Numerics.BigInteger secret = P521Curve.ReduceScalar(expanded.AsSpan(0, P521Curve.Size).ToArray());
				if (secret.IsZero)
					throw new InvalidOperationException("The derived P-521 master secret key is zero.");
				secretBytes = P521Curve.ToBigEndianFixed(secret, P521Curve.Size);
				return new P521ExtKey(P521PrivateKey.FromBytes(secretBytes),
					expanded.AsSpan(P521Curve.Size, 64).ToArray(), 0, new byte[4], 0);
			}
			finally
			{
				CryptographicOperations.ZeroMemory(expanded);
				if (secretBytes is not null)
					CryptographicOperations.ZeroMemory(secretBytes);
			}
		}

		public P521ExtKey Derive(uint index)
		{
			ThrowIfDisposed();
			if (Depth == byte.MaxValue)
				throw new InvalidOperationException("P-521 extended key depth cannot exceed 255.");
			bool hardened = index >= HardenedBit;
			byte[] indexBytes = new byte[4];
			BinaryPrimitives.WriteUInt32BigEndian(indexBytes, index);
			byte[]? secretBytes = null;
			byte[]? expanded = null;
			byte[]? childBytes = null;
			try
			{
				secretBytes = _privateKey.ToBytes();
				expanded = P521Curve.Expand(P521Curve.HdKeySize,
					hardened ? P521Curve.HdHardenedTag : P521Curve.HdNormalTag,
					_chainCode, hardened ? secretBytes : PubKey.ToBytes(), indexBytes);
				System.Numerics.BigInteger secret = P521Curve.FromBigEndian(secretBytes);
				System.Numerics.BigInteger tweak = P521Curve.ReduceScalar(expanded.AsSpan(0, P521Curve.Size).ToArray());
				System.Numerics.BigInteger childSecret = P521Curve.AddScalars(secret, tweak);
				if (childSecret.IsZero)
					throw new InvalidOperationException("The derived P-521 child secret key is zero.");
				childBytes = P521Curve.ToBigEndianFixed(childSecret, P521Curve.Size);
				return new P521ExtKey(P521PrivateKey.FromBytes(childBytes),
					expanded.AsSpan(P521Curve.Size, 64).ToArray(), (byte)(Depth + 1),
					P521ExtPubKey.Fingerprint(PubKey), index);
			}
			finally
			{
				if (secretBytes is not null)
					CryptographicOperations.ZeroMemory(secretBytes);
				if (expanded is not null)
					CryptographicOperations.ZeroMemory(expanded);
				if (childBytes is not null)
					CryptographicOperations.ZeroMemory(childBytes);
			}
		}

		public P521ExtPubKey Neuter()
		{
			ThrowIfDisposed();
			return new P521ExtPubKey(PubKey, (byte[])_chainCode.Clone(), Depth, (byte[])_parentFingerprint.Clone(), ChildIndex);
		}

		public P521PrivateKey ToPrivateKey()
		{
			ThrowIfDisposed();
			byte[] bytes = _privateKey.ToBytes();
			try
			{
				return P521PrivateKey.FromBytes(bytes);
			}
			finally
			{
				CryptographicOperations.ZeroMemory(bytes);
			}
		}

		public byte[] ToBytes()
		{
			ThrowIfDisposed();
			var result = new byte[EncodedSize];
			P521ExtKeyCodec.WriteHeader(result, PrivateKind, Depth, _parentFingerprint, ChildIndex, _chainCode, _privateKey.ToBytes());
			return result;
		}

		public static P521ExtKey Parse(ReadOnlySpan<byte> encoded) =>
			TryParse(encoded, out P521ExtKey? result) ? result! : throw new FormatException("Invalid P-521 extended private key.");

		public static bool TryParse(ReadOnlySpan<byte> encoded, [NotNullWhen(true)] out P521ExtKey? result)
		{
			result = null;
			if (!P521ExtKeyCodec.TryParseHeader(encoded, PrivateKind, out byte depth, out byte[] parentFingerprint,
				out uint childIndex, out byte[] chainCode, out byte[] keyBytes))
				return false;
			try
			{
				result = new P521ExtKey(P521PrivateKey.FromBytes(keyBytes), chainCode, depth, parentFingerprint, childIndex);
				return true;
			}
			catch (ArgumentException)
			{
				return false;
			}
		}

		public void Dispose()
		{
			if (Interlocked.Exchange(ref _disposed, 1) != 0)
				return;
			_privateKey.Dispose();
			CryptographicOperations.ZeroMemory(_chainCode);
		}

		private void ThrowIfDisposed()
		{
			if (Volatile.Read(ref _disposed) != 0)
				throw new ObjectDisposedException(nameof(P521ExtKey));
		}
	}

	internal static class P521ExtKeyCodec
	{
		private static readonly byte[] Magic = { (byte)'P', (byte)'5', (byte)'2', (byte)'1' };

		internal static void WriteHeader(byte[] destination, byte kind, byte depth, byte[] parentFingerprint,
			uint childIndex, byte[] chainCode, byte[] keyBytes)
		{
			if (destination.Length != 146)
				throw new ArgumentException("Invalid P-521 extended key buffer.", nameof(destination));
			Magic.CopyTo(destination, 0);
			destination[4] = 0x04;
			destination[5] = 0x01;
			destination[6] = kind;
			destination[7] = depth;
			parentFingerprint.CopyTo(destination, 8);
			BinaryPrimitives.WriteUInt32BigEndian(destination.AsSpan(12, 4), childIndex);
			chainCode.CopyTo(destination, 16);
			keyBytes.CopyTo(destination, 80);
		}

		internal static bool TryParseHeader(ReadOnlySpan<byte> encoded, byte expectedKind, out byte depth,
			out byte[] parentFingerprint, out uint childIndex, out byte[] chainCode, out byte[] keyBytes)
		{
			depth = 0;
			parentFingerprint = Array.Empty<byte>();
			childIndex = 0;
			chainCode = Array.Empty<byte>();
			keyBytes = Array.Empty<byte>();
			if (encoded.Length != 146 || !encoded.Slice(0, 4).SequenceEqual(Magic) ||
				encoded[4] != 0x04 || encoded[5] != 0x01 || encoded[6] != expectedKind)
				return false;
			depth = encoded[7];
			parentFingerprint = encoded.Slice(8, 4).ToArray();
			childIndex = BinaryPrimitives.ReadUInt32BigEndian(encoded.Slice(12, 4));
			chainCode = encoded.Slice(16, 64).ToArray();
			keyBytes = encoded.Slice(80, 66).ToArray();
			return true;
		}
	}
}
#endif
