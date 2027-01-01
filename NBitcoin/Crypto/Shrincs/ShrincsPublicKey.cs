#if HAS_SPAN
#nullable enable
using System;
using System.Diagnostics.CodeAnalysis;

namespace NBitcoin.Crypto
{
	/// <summary>Experimental SHRINCS draft v0.2.0 public key.</summary>
	public sealed class ShrincsPublicKey : IEquatable<ShrincsPublicKey>
	{
		public const int Size = 48;
		public const int StatelessSignatureSize = SignatureHeaderSize + ShrincsStateless.SignatureSize;
		internal const int RootHeight = 255;
		internal const int ElementSize = 16;
		internal const int SignatureHeaderSize = 1 + ElementSize;
		private readonly byte[] _bytes;

		/// <summary>Creates a public key from the 48-byte draft encoding.</summary>
		public ShrincsPublicKey(ReadOnlySpan<byte> publicKey)
		{
			if (publicKey.Length != Size)
				throw new ArgumentException("A SHRINCS public key must have 48 bytes.", nameof(publicKey));
			_bytes = publicKey.ToArray();
		}

		/// <summary>Attempts to create a public key from its draft encoding.</summary>
		public static bool TryCreate(ReadOnlySpan<byte> publicKey, [NotNullWhen(true)] out ShrincsPublicKey? result)
		{
			result = publicKey.Length == Size ? new ShrincsPublicKey(publicKey) : null;
			return result is not null;
		}

		/// <summary>Returns a copy of the draft encoding.</summary>
		public byte[] ToBytes() => (byte[])_bytes.Clone();

		internal ReadOnlySpan<byte> Seed => _bytes.AsSpan(0, ElementSize);
		internal ReadOnlySpan<byte> StatelessRoot => _bytes.AsSpan(ElementSize, ElementSize);
		internal ReadOnlySpan<byte> StatefulRoot => _bytes.AsSpan(2 * ElementSize, ElementSize);

		/// <summary>Verifies a signature using the same context supplied when signing.</summary>
		public bool Verify(ReadOnlySpan<byte> message, ReadOnlySpan<byte> signature, ReadOnlySpan<byte> context = default) =>
			Verify(message, signature, context, false);

		internal bool Verify(ReadOnlySpan<byte> message, ReadOnlySpan<byte> signature, ReadOnlySpan<byte> context, bool bip363)
		{
			if (context.Length > byte.MaxValue || signature.IsEmpty)
				return false;

			int height = signature[0];
			Span<byte> digest = stackalloc byte[32];
			if (height == RootHeight)
			{
				if (signature.Length != StatelessSignatureSize)
					return false;
				using var hash = new ShrincsHash(Seed);
				hash.MessageDigest(digest, signature.Slice(1, ElementSize), StatelessRoot, StatefulRoot,
					default, context, message);
				return ShrincsStateless.Verify(hash, StatelessRoot, digest, signature.Slice(SignatureHeaderSize));
			}

			int depth = RootHeight - height;
			int indexSize = LeafIndexSize(depth, bip363);
			int headerSize = SignatureHeaderSize + indexSize;
			if (signature.Length != headerSize + StatefulBodySize(depth))
				return false;

			ulong index = 0;
			foreach (byte value in signature.Slice(SignatureHeaderSize, indexSize))
				index = (index << 8) | value;
			if (depth < 64 && index >= (1UL << depth))
				return false;

			Span<byte> leaf = stackalloc byte[9];
			ShrincsHash.WriteLeaf(leaf, height, index);
			using var statefulHash = new ShrincsHash(Seed);
			statefulHash.MessageDigest(digest, signature.Slice(1, ElementSize), StatefulRoot, StatelessRoot,
				leaf, context, message);
			return ShrincsStateful.Verify(statefulHash, StatefulRoot, height, index, digest, signature.Slice(headerSize));
		}

		internal static int LeafIndexSize(int depth, bool bip363 = false) => (Math.Min(depth, bip363 ? 32 : 64) + 7) / 8;
		internal static int StatefulBodySize(int depth) => ShrincsStateful.WotsSignatureSize + depth * ElementSize;

		public bool Equals(ShrincsPublicKey? other) => other is not null && _bytes.AsSpan().SequenceEqual(other._bytes);
		public override bool Equals(object? obj) => obj is ShrincsPublicKey other && Equals(other);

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
