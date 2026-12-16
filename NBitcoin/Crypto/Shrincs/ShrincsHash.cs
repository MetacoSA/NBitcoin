#if HAS_SPAN
using System;
using System.Buffers.Binary;
using System.Security.Cryptography;

namespace NBitcoin.Crypto
{
	internal enum ShrincsAddress : byte
	{
		WotsTwHash = 0,
		WotsTwPk = 1,
		XmssTree = 2,
		ForsTree = 3,
		ForsRoots = 4,
		WotsTwPrf = 5,
		ForsPrf = 6,
		WotsCHash = 16,
		WotsCPk = 17,
		FxmssTree = 18,
		WotsCPrf = 21,
		WotsCGrind = 22
	}

	internal sealed class ShrincsHash : IDisposable
	{
		private const int SeedSize = 16;
		private const int BlockSize = 64;
		private const int AddressPrefixSize = 10;
		private const int AddressSize = 22;
		private readonly SHA256 _sha256 = SHA256.Create();
		private readonly byte[] _paddedSeed = new byte[BlockSize];

		internal ShrincsHash(ReadOnlySpan<byte> pkSeed)
		{
			pkSeed.CopyTo(_paddedSeed);
		}

		internal void Hash(Span<byte> destination, ReadOnlySpan<byte> input, int height, ulong index,
			ShrincsAddress type, int word1 = 0, int word2 = 0, int word3 = 0)
		{
			Span<byte> buffer = stackalloc byte[BlockSize + AddressSize + input.Length];
			try
			{
				_paddedSeed.AsSpan().CopyTo(buffer);
				Span<byte> address = buffer.Slice(BlockSize, AddressSize);
				WriteAddressPrefix(address, height, index, type);
				BinaryPrimitives.WriteInt32BigEndian(address.Slice(10), word1);
				BinaryPrimitives.WriteInt32BigEndian(address.Slice(14), word2);
				BinaryPrimitives.WriteInt32BigEndian(address.Slice(18), word3);
				input.CopyTo(buffer.Slice(BlockSize + AddressSize));
				HashTruncated(destination, buffer);
			}
			finally
			{
				CryptographicOperations.ZeroMemory(buffer.Slice(BlockSize + AddressSize));
			}
		}

		internal void Grind(Span<byte> destination, ReadOnlySpan<byte> digest, int height, ulong index, int counter)
		{
			Span<byte> buffer = stackalloc byte[BlockSize + AddressPrefixSize + 32 + 8 + 2];
			_paddedSeed.AsSpan().CopyTo(buffer);
			WriteAddressPrefix(buffer.Slice(BlockSize), height, index, ShrincsAddress.WotsCGrind);
			digest.CopyTo(buffer.Slice(BlockSize + AddressPrefixSize, 32));
			buffer.Slice(buffer.Length - 10, 8).Clear();
			BinaryPrimitives.WriteUInt16BigEndian(buffer.Slice(buffer.Length - 2), (ushort)counter);
			HashTruncated(destination, buffer);
		}

		private static void WriteAddressPrefix(Span<byte> address, int height, ulong index, ShrincsAddress type)
		{
			address[0] = (byte)height;
			BinaryPrimitives.WriteUInt64BigEndian(address.Slice(1), index);
			address[9] = (byte)type;
		}

		private void HashTruncated(Span<byte> destination, ReadOnlySpan<byte> input)
		{
			Span<byte> digest = stackalloc byte[32];
			try
			{
				Hash256(digest, input);
				digest.Slice(0, SeedSize).CopyTo(destination);
			}
			finally
			{
				CryptographicOperations.ZeroMemory(digest);
			}
		}

		private void Hash256(Span<byte> destination, ReadOnlySpan<byte> input)
		{
			if (!_sha256.TryComputeHash(input, destination, out _))
				throw new CryptographicException("The SHA-256 destination is too short.");
		}

		internal static void WriteLeaf(Span<byte> destination, int height, ulong index)
		{
			destination[0] = (byte)height;
			BinaryPrimitives.WriteUInt64BigEndian(destination.Slice(1), index);
		}

		internal void MessageDigest(Span<byte> destination, ReadOnlySpan<byte> randomizer,
			ReadOnlySpan<byte> signingRoot, ReadOnlySpan<byte> otherRoot, ReadOnlySpan<byte> leaf,
			ReadOnlySpan<byte> context, ReadOnlySpan<byte> message)
		{
			Span<byte> buffer = stackalloc byte[64 + 9];
			Span<byte> prefix = buffer.Slice(0, 32);
			randomizer.CopyTo(prefix);
			_paddedSeed.AsSpan(0, SeedSize).CopyTo(prefix.Slice(SeedSize));

			using (var sha256 = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
			{
				sha256.AppendData(prefix);
				sha256.AppendData(signingRoot);
				sha256.AppendData(leaf);
				AppendContextualizedMessage(sha256, otherRoot, context, message);
				Finish(sha256, buffer.Slice(32, 32));
			}

			// H_msg_sl appends four zero bytes. H_msg_sf appends the nine-byte leaf address.
			Span<byte> suffix = buffer.Slice(64, leaf.IsEmpty ? 4 : 9);
			suffix.Clear();
			leaf.CopyTo(suffix);
			Hash256(destination, buffer.Slice(0, 64 + suffix.Length));
		}

		internal static void MessageRandomizer(Span<byte> destination, ReadOnlySpan<byte> skPrf,
			ReadOnlySpan<byte> randomizationSeed, ReadOnlySpan<byte> otherRoot, ReadOnlySpan<byte> leaf,
			ReadOnlySpan<byte> context, ReadOnlySpan<byte> message)
		{
			// HMAC pads the stateless key with zeroes. The stateful key has a 0xFF suffix.
#if NET10_0_OR_GREATER
			Span<byte> key = stackalloc byte[leaf.IsEmpty ? SeedSize : BlockSize];
#else
			byte[] key = new byte[leaf.IsEmpty ? SeedSize : BlockSize];
#endif
			Span<byte> keyBytes = key;
			Span<byte> digest = stackalloc byte[32];
			try
			{
				skPrf.CopyTo(keyBytes);
				keyBytes.Slice(SeedSize).Fill(0xFF);
				using var hmac = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, key);
				hmac.AppendData(randomizationSeed);
				hmac.AppendData(leaf);
				AppendContextualizedMessage(hmac, otherRoot, context, message);
				Finish(hmac, digest);
				digest.Slice(0, SeedSize).CopyTo(destination);
			}
			finally
			{
				CryptographicOperations.ZeroMemory(keyBytes);
				CryptographicOperations.ZeroMemory(digest);
			}
		}

		private static void AppendContextualizedMessage(IncrementalHash sha256, ReadOnlySpan<byte> otherRoot,
			ReadOnlySpan<byte> context, ReadOnlySpan<byte> message)
		{
			Span<byte> header = stackalloc byte[2] { 0, (byte)context.Length };
			sha256.AppendData(header);
			sha256.AppendData(context);
			sha256.AppendData(otherRoot);
			sha256.AppendData(message);
		}

		private static void Finish(IncrementalHash sha256, Span<byte> destination)
		{
			if (!sha256.TryGetHashAndReset(destination, out _))
				throw new CryptographicException("The SHA-256 destination is too short.");
		}

		public void Dispose()
		{
			_sha256.Dispose();
		}
	}
}
#endif
