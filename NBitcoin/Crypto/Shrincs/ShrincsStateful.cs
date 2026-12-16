#if HAS_SPAN
using System;
using System.Buffers.Binary;
using System.Security.Cryptography;

namespace NBitcoin.Crypto
{
	internal sealed class ShrincsStateful
	{
		private const int NodeSize = 16;
		private const int RootHeight = 255;
		private const int ChainCount = 32;
		private const int ChainEnd = 15;
		private const int ConstantSum = 240;
		private const int CounterSize = 2;
		internal const int WotsSignatureSize = CounterSize + ChainCount * NodeSize;

		private readonly ShrincsTreeShape _shape;
		private readonly int _depth;
		private readonly byte[] _nodes;

		internal ShrincsStateful(ShrincsHash hash, ReadOnlySpan<byte> skSeed, ShrincsTreeShape shape, int depth, Span<byte> root)
		{
			_shape = shape;
			_depth = depth;
			if (shape == ShrincsTreeShape.Balanced)
			{
				// Store the balanced tree in heap order, with the root at slot one.
				int leaves = 1 << depth;
				_nodes = new byte[2 * leaves * NodeSize];
				for (int index = 0; index < leaves; index++)
					BuildLeaf(hash, skSeed, RootHeight - depth, (ulong)index, Node(leaves + index));

				for (int level = depth - 1; level >= 0; level--)
				{
					int width = 1 << level;
					for (int index = 0; index < width; index++)
					{
						int slot = width + index;
						hash.Hash(Node(slot), Children(2 * slot), RootHeight - level, (ulong)index, ShrincsAddress.FxmssTree);
					}
				}
				Node(1).CopyTo(root);
			}
			else
			{
				// Each level stores its left spine node and right leaf in adjacent slots.
				_nodes = new byte[2 * (depth + 1) * NodeSize];
				BuildLeaf(hash, skSeed, RootHeight - depth, 0, Node(2 * depth));
				for (int level = depth; level > 0; level--)
				{
					BuildLeaf(hash, skSeed, RootHeight - level, 1, Node(2 * level + 1));
					hash.Hash(Node(2 * (level - 1)), Children(2 * level), RootHeight - level + 1, 0, ShrincsAddress.FxmssTree);
				}
				Node(0).CopyTo(root);
			}
		}

		internal void Sign(ShrincsHash hash, ReadOnlySpan<byte> skSeed, int height, ulong index, ReadOnlySpan<byte> digest, Span<byte> signature)
		{
			Span<byte> digits = stackalloc byte[NodeSize];
			int counter = 0;
			while (!MapDigest(hash, height, index, digest, (ushort)counter, digits))
			{
				if (++counter > ushort.MaxValue)
					throw new CryptographicException("SHRINCS WOTS+C grinding exhausted all counters.");
			}
			BinaryPrimitives.WriteUInt16BigEndian(signature, (ushort)counter);

			Span<byte> element = stackalloc byte[NodeSize];
			try
			{
				for (int chain = 0; chain < ChainCount; chain++)
				{
					StartChain(hash, skSeed, height, index, chain, element);
					IterateChain(hash, height, index, chain, 0, Digit(digits, chain), element);
					element.CopyTo(signature.Slice(CounterSize + chain * NodeSize, NodeSize));
				}
			}
			finally
			{
				CryptographicOperations.ZeroMemory(element);
			}

			int depth = RootHeight - height;
			int offset = WotsSignatureSize;
			for (int level = depth; level > 0; level--)
			{
				int firstSlot = _shape == ShrincsTreeShape.Balanced ? 1 << level : 2 * level;
				Node(firstSlot + (int)(index ^ 1)).CopyTo(signature.Slice(offset, NodeSize));
				offset += NodeSize;
				index >>= 1;
			}
		}

		internal static bool Verify(ShrincsHash hash, ReadOnlySpan<byte> root, int height, ulong index, ReadOnlySpan<byte> digest, ReadOnlySpan<byte> signature)
		{
			Span<byte> digits = stackalloc byte[NodeSize];
			ushort counter = BinaryPrimitives.ReadUInt16BigEndian(signature);
			if (!MapDigest(hash, height, index, digest, counter, digits))
				return false;

			Span<byte> chains = stackalloc byte[ChainCount * NodeSize];
			signature.Slice(CounterSize, chains.Length).CopyTo(chains);
			for (int chain = 0; chain < ChainCount; chain++)
				IterateChain(hash, height, index, chain, Digit(digits, chain), ChainEnd, chains.Slice(chain * NodeSize, NodeSize));

			Span<byte> node = stackalloc byte[NodeSize];
			hash.Hash(node, chains, height, index, ShrincsAddress.WotsCPk);

			Span<byte> children = stackalloc byte[2 * NodeSize];
			int offset = WotsSignatureSize;
			for (int parentHeight = height + 1; parentHeight <= RootHeight; parentHeight++)
			{
				int nodeOffset = (int)(index & 1) * NodeSize;
				node.CopyTo(children.Slice(nodeOffset, NodeSize));
				signature.Slice(offset, NodeSize).CopyTo(children.Slice(NodeSize - nodeOffset, NodeSize));
				// Shift one bit at a time so indexes reach zero at depths of 64 or more.
				index >>= 1;
				hash.Hash(node, children, parentHeight, index, ShrincsAddress.FxmssTree);
				offset += NodeSize;
			}

			return CryptographicOperations.FixedTimeEquals(node, root);
		}

		private Span<byte> Node(int slot) => _nodes.AsSpan(slot * NodeSize, NodeSize);

		private ReadOnlySpan<byte> Children(int leftSlot) => _nodes.AsSpan(leftSlot * NodeSize, 2 * NodeSize);

		private void BuildLeaf(ShrincsHash hash, ReadOnlySpan<byte> skSeed, int height, ulong index, Span<byte> node)
		{
			Span<byte> chains = stackalloc byte[ChainCount * NodeSize];
			try
			{
				for (int chain = 0; chain < ChainCount; chain++)
				{
					Span<byte> element = chains.Slice(chain * NodeSize, NodeSize);
					StartChain(hash, skSeed, height, index, chain, element);
					IterateChain(hash, height, index, chain, 0, ChainEnd, element);
				}
				hash.Hash(node, chains, height, index, ShrincsAddress.WotsCPk);
			}
			finally
			{
				CryptographicOperations.ZeroMemory(chains);
			}
		}

		private void StartChain(ShrincsHash hash, ReadOnlySpan<byte> skSeed, int height, ulong index, int chain, Span<byte> element)
		{
			int structure = ((int)_shape << 24) | (_depth << 16);
			hash.Hash(element, skSeed, height, index, ShrincsAddress.WotsCPrf, word1: structure, word2: chain);
		}

		private static void IterateChain(ShrincsHash hash, int height, ulong index, int chain, int start, int end, Span<byte> element)
		{
			for (int step = start; step < end; step++)
				hash.Hash(element, element, height, index, ShrincsAddress.WotsCHash, word2: chain, word3: step);
		}

		private static bool MapDigest(ShrincsHash hash, int height, ulong index, ReadOnlySpan<byte> digest, ushort counter, Span<byte> digits)
		{
			hash.Grind(digits, digest, height, index, counter);
			int sum = 0;
			foreach (byte pair in digits)
				sum += (pair >> 4) + (pair & 15);
			return sum == ConstantSum;
		}

		private static int Digit(ReadOnlySpan<byte> digits, int chain)
		{
			return (digits[chain >> 1] >> ((1 - (chain & 1)) * 4)) & 15;
		}
	}
}
#endif
