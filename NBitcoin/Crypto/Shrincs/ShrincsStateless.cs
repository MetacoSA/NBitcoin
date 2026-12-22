#if HAS_SPAN
using System;
using System.Buffers.Binary;
using System.Security.Cryptography;

namespace NBitcoin.Crypto
{
	internal static class ShrincsStateless
	{
		private const int NodeSize = 16;
		private const int LayerCount = 5;
		private const int XmssHeight = 9;
		private const int XmssLeafMask = (1 << XmssHeight) - 1;
		private const int WotsChainCount = 2 * NodeSize + 3;
		private const int WotsChainEnd = 15;
		private const int WotsSignatureSize = WotsChainCount * NodeSize;
		private const int XmssSignatureSize = WotsSignatureSize + XmssHeight * NodeSize;
		private const int ForsHeight = 13;
		private const int ForsTreeCount = 10;
		private const int ForsTreeSignatureSize = (1 + ForsHeight) * NodeSize;
		private const int ForsSignatureSize = ForsTreeCount * ForsTreeSignatureSize;
		private const int ForsDigestSize = (ForsTreeCount * ForsHeight + 7) / 8;
		internal const int SignatureSize = ForsSignatureSize + LayerCount * XmssSignatureSize;

		internal static void Root(ShrincsHash hash, ReadOnlySpan<byte> skSeed, Span<byte> root)
		{
			XmssNode(hash, skSeed, LayerCount - 1, 0, XmssHeight, 0, root);
		}

		internal static void Sign(ShrincsHash hash, ReadOnlySpan<byte> skSeed, ReadOnlySpan<byte> digest, Span<byte> signature)
		{
			ReadDigestIndexes(digest, out ulong tree, out int keypair);
			Span<byte> message = stackalloc byte[NodeSize];
			Span<byte> chainStops = stackalloc byte[WotsChainCount];
			Span<byte> forsSignature = signature.Slice(0, ForsSignatureSize);
			SignFors(hash, skSeed, tree, keypair, digest, forsSignature);
			RecoverFors(hash, tree, keypair, digest, forsSignature, message);

			for (int layer = 0; layer < LayerCount; layer++)
			{
				int offset = ForsSignatureSize + layer * XmssSignatureSize;
				Span<byte> xmssSignature = signature.Slice(offset, XmssSignatureSize);
				Span<byte> wotsSignature = xmssSignature.Slice(0, WotsSignatureSize);
				Span<byte> path = xmssSignature.Slice(WotsSignatureSize);
				WotsChainStops(message, chainStops);
				GenerateWots(hash, skSeed, layer, tree, keypair, chainStops, wotsSignature, message);
				for (int height = 0; height < XmssHeight; height++)
				{
					int sibling = (keypair >> height) ^ 1;
					XmssNode(hash, skSeed, layer, tree, height, sibling, path.Slice(height * NodeSize, NodeSize));
				}

				if (layer + 1 < LayerCount)
					RecoverPath(hash, layer, tree, 0, keypair, ShrincsAddress.XmssTree, path, message);

				keypair = (int)(tree & XmssLeafMask);
				tree >>= XmssHeight;
			}
		}

		internal static bool Verify(ShrincsHash hash, ReadOnlySpan<byte> root, ReadOnlySpan<byte> digest, ReadOnlySpan<byte> signature)
		{
			ReadDigestIndexes(digest, out ulong tree, out int keypair);
			Span<byte> message = stackalloc byte[NodeSize];
			RecoverFors(hash, tree, keypair, digest, signature.Slice(0, ForsSignatureSize), message);
			for (int layer = 0; layer < LayerCount; layer++)
			{
				int offset = ForsSignatureSize + layer * XmssSignatureSize;
				ReadOnlySpan<byte> xmssSignature = signature.Slice(offset, XmssSignatureSize);
				RecoverWots(hash, layer, tree, keypair, message, xmssSignature.Slice(0, WotsSignatureSize), message);
				RecoverPath(hash, layer, tree, 0, keypair, ShrincsAddress.XmssTree, xmssSignature.Slice(WotsSignatureSize), message);
				keypair = (int)(tree & XmssLeafMask);
				tree >>= XmssHeight;
			}
			return CryptographicOperations.FixedTimeEquals(root, message);
		}

		private static void ReadDigestIndexes(ReadOnlySpan<byte> digest, out ulong tree, out int keypair)
		{
			// The tree index occupies five bytes and uses the low 36 bits.
			tree = ((ulong)(digest[ForsDigestSize] & 15) << 32)
				| BinaryPrimitives.ReadUInt32BigEndian(digest.Slice(ForsDigestSize + 1));
			keypair = BinaryPrimitives.ReadUInt16BigEndian(digest.Slice(ForsDigestSize + 5)) & XmssLeafMask;
		}

		private static void WotsChainStops(ReadOnlySpan<byte> message, Span<byte> stops)
		{
			int checksum = 2 * NodeSize * WotsChainEnd;
			for (int i = 0; i < NodeSize; i++)
			{
				int high = message[i] >> 4;
				int low = message[i] & WotsChainEnd;
				stops[2 * i] = (byte)high;
				stops[2 * i + 1] = (byte)low;
				checksum -= high + low;
			}
			stops[2 * NodeSize] = (byte)(checksum >> 8);
			stops[2 * NodeSize + 1] = (byte)((checksum >> 4) & WotsChainEnd);
			stops[2 * NodeSize + 2] = (byte)(checksum & WotsChainEnd);
		}

		private static void GenerateWots(ShrincsHash hash, ReadOnlySpan<byte> skSeed, int layer, ulong tree,
			int keypair, ReadOnlySpan<byte> stops, Span<byte> signature, Span<byte> output)
		{
			Span<byte> endpoints = stackalloc byte[WotsSignatureSize];
			try
			{
				for (int chain = 0; chain < WotsChainCount; chain++)
				{
					int offset = chain * NodeSize;
					Span<byte> node = endpoints.Slice(offset, NodeSize);
					hash.Hash(node, skSeed, layer, tree, ShrincsAddress.WotsTwPrf, keypair, chain);
					int start = 0;
					// When signing, capture the prescribed chain node on the way to its endpoint.
					if (!signature.IsEmpty)
					{
						start = stops[chain];
						AdvanceWots(hash, layer, tree, keypair, chain, 0, start, node);
						node.CopyTo(signature.Slice(offset, NodeSize));
					}
					AdvanceWots(hash, layer, tree, keypair, chain, start, WotsChainEnd, node);
				}
				hash.Hash(output, endpoints, layer, tree, ShrincsAddress.WotsTwPk, keypair);
			}
			finally
			{
				CryptographicOperations.ZeroMemory(endpoints);
			}
		}

		private static void RecoverWots(ShrincsHash hash, int layer, ulong tree, int keypair,
			ReadOnlySpan<byte> message, ReadOnlySpan<byte> signature, Span<byte> output)
		{
			Span<byte> stops = stackalloc byte[WotsChainCount];
			WotsChainStops(message, stops);
			Span<byte> endpoints = stackalloc byte[WotsSignatureSize];
			signature.CopyTo(endpoints);
			for (int chain = 0; chain < WotsChainCount; chain++)
			{
				Span<byte> node = endpoints.Slice(chain * NodeSize, NodeSize);
				AdvanceWots(hash, layer, tree, keypair, chain, stops[chain], WotsChainEnd, node);
			}
			hash.Hash(output, endpoints, layer, tree, ShrincsAddress.WotsTwPk, keypair);
		}

		private static void AdvanceWots(ShrincsHash hash, int layer, ulong tree, int keypair, int chain,
			int start, int end, Span<byte> node)
		{
			for (int step = start; step < end; step++)
				hash.Hash(node, node, layer, tree, ShrincsAddress.WotsTwHash, keypair, chain, step);
		}

		private static void XmssNode(ShrincsHash hash, ReadOnlySpan<byte> skSeed, int layer, ulong tree,
			int height, int index, Span<byte> output)
		{
			if (height == 0)
			{
				GenerateWots(hash, skSeed, layer, tree, index, default, default, output);
				return;
			}

			Span<byte> children = stackalloc byte[2 * NodeSize];
			XmssNode(hash, skSeed, layer, tree, height - 1, index << 1, children.Slice(0, NodeSize));
			XmssNode(hash, skSeed, layer, tree, height - 1, (index << 1) + 1, children.Slice(NodeSize));
			hash.Hash(output, children, layer, tree, ShrincsAddress.XmssTree, word2: height, word3: index);
		}

		private static int ForsLeafIndex(ReadOnlySpan<byte> digest, int treeNumber)
		{
			// Read each 13-bit index most-significant bit first from the FORS digest.
			int bitOffset = treeNumber * ForsHeight;
			int offset = bitOffset / 8;
			int bits = (digest[offset] << 16) | (digest[offset + 1] << 8) | digest[offset + 2];
			int leaf = (bits >> (24 - ForsHeight - bitOffset % 8)) & ((1 << ForsHeight) - 1);
			return (treeNumber << ForsHeight) + leaf;
		}

		private static void SignFors(ShrincsHash hash, ReadOnlySpan<byte> skSeed, ulong tree, int keypair,
			ReadOnlySpan<byte> digest, Span<byte> signature)
		{
			for (int treeNumber = 0; treeNumber < ForsTreeCount; treeNumber++)
			{
				int index = ForsLeafIndex(digest, treeNumber);
				Span<byte> treeSignature = signature.Slice(treeNumber * ForsTreeSignatureSize, ForsTreeSignatureSize);
				hash.Hash(treeSignature.Slice(0, NodeSize), skSeed, 0, tree, ShrincsAddress.ForsPrf, keypair, word3: index);
				for (int height = 0; height < ForsHeight; height++)
				{
					int sibling = (index >> height) ^ 1;
					ForsNode(hash, skSeed, tree, keypair, height, sibling, treeSignature.Slice((height + 1) * NodeSize, NodeSize));
				}
			}
		}

		private static void ForsNode(ShrincsHash hash, ReadOnlySpan<byte> skSeed, ulong tree, int keypair,
			int height, int index, Span<byte> output)
		{
			if (height == 0)
			{
				Span<byte> preimage = stackalloc byte[NodeSize];
				try
				{
					hash.Hash(preimage, skSeed, 0, tree, ShrincsAddress.ForsPrf, keypair, word3: index);
					hash.Hash(output, preimage, 0, tree, ShrincsAddress.ForsTree, keypair, word3: index);
				}
				finally
				{
					CryptographicOperations.ZeroMemory(preimage);
				}
				return;
			}

			Span<byte> children = stackalloc byte[2 * NodeSize];
			ForsNode(hash, skSeed, tree, keypair, height - 1, index << 1, children.Slice(0, NodeSize));
			ForsNode(hash, skSeed, tree, keypair, height - 1, (index << 1) + 1, children.Slice(NodeSize));
			hash.Hash(output, children, 0, tree, ShrincsAddress.ForsTree, keypair, height, index);
		}

		private static void RecoverFors(ShrincsHash hash, ulong tree, int keypair,
			ReadOnlySpan<byte> digest, ReadOnlySpan<byte> signature, Span<byte> output)
		{
			Span<byte> roots = stackalloc byte[ForsTreeCount * NodeSize];
			for (int treeNumber = 0; treeNumber < ForsTreeCount; treeNumber++)
			{
				int index = ForsLeafIndex(digest, treeNumber);
				ReadOnlySpan<byte> treeSignature = signature.Slice(treeNumber * ForsTreeSignatureSize, ForsTreeSignatureSize);
				Span<byte> node = roots.Slice(treeNumber * NodeSize, NodeSize);
				hash.Hash(node, treeSignature.Slice(0, NodeSize), 0, tree, ShrincsAddress.ForsTree, keypair, word3: index);
				RecoverPath(hash, 0, tree, keypair, index, ShrincsAddress.ForsTree, treeSignature.Slice(NodeSize), node);
			}
			hash.Hash(output, roots, 0, tree, ShrincsAddress.ForsRoots, keypair);
		}

		private static void RecoverPath(ShrincsHash hash, int layer, ulong tree, int keypair, int index,
			ShrincsAddress type, ReadOnlySpan<byte> path, Span<byte> node)
		{
			Span<byte> children = stackalloc byte[2 * NodeSize];
			for (int offset = 0; offset < path.Length; offset += NodeSize)
			{
				int side = index & 1;
				node.CopyTo(children.Slice(side * NodeSize, NodeSize));
				path.Slice(offset, NodeSize).CopyTo(children.Slice((1 - side) * NodeSize, NodeSize));
				index >>= 1;
				int height = offset / NodeSize + 1;
				hash.Hash(node, children, layer, tree, type, keypair, height, index);
			}
		}
	}
}
#endif
