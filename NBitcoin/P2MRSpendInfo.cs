#nullable enable
#if HAS_SPAN
using System;
using System.Collections.Generic;
using System.Linq;

namespace NBitcoin
{
	public sealed class P2MRSpendInfo
	{
		private readonly TapScript? leaf;
		private readonly P2MRSpendInfo? left;
		private readonly P2MRSpendInfo? right;
		private readonly int height;

		private P2MRSpendInfo(uint256 merkleRoot, TapScript? leaf = null, P2MRSpendInfo? left = null, P2MRSpendInfo? right = null, int height = 0)
		{
			MerkleRoot = merkleRoot;
			this.leaf = leaf;
			this.left = left;
			this.right = right;
			this.height = height;
		}

		public uint256 MerkleRoot { get; }
		public Script ScriptPubKey => PayToP2MRTemplate.Instance.GenerateScriptPubKey(MerkleRoot);

		public BitcoinP2MRAddress GetAddress(Network network) => new BitcoinP2MRAddress(MerkleRoot, network);

		public static P2MRSpendInfo FromLeaf(TapScript leaf)
		{
			if (leaf is null)
				throw new ArgumentNullException(nameof(leaf));
			if (((byte)leaf.Version & 1) != 0)
				throw new ArgumentException("A leaf version must be even.", nameof(leaf));
			return new P2MRSpendInfo(leaf.LeafHash, leaf);
		}

		public static P2MRSpendInfo FromHiddenNode(uint256 merkleRoot) =>
			new P2MRSpendInfo(merkleRoot ?? throw new ArgumentNullException(nameof(merkleRoot)));

		public static P2MRSpendInfo Combine(P2MRSpendInfo left, P2MRSpendInfo right)
		{
			if (left is null)
				throw new ArgumentNullException(nameof(left));
			if (right is null)
				throw new ArgumentNullException(nameof(right));
			int height = Math.Max(left.height, right.height) + 1;
			if (height > P2MRControlBlock.MaxDepth)
				throw new ArgumentException("A P2MR tree cannot exceed 128 levels.");
			return new P2MRSpendInfo(P2MRControlBlock.ComputeBranchHash(left.MerkleRoot, right.MerkleRoot), left: left, right: right, height: height);
		}

		public P2MRControlBlock GetControlBlock(TapScript leaf)
		{
			if (leaf is null)
				throw new ArgumentNullException(nameof(leaf));
			var paths = new Dictionary<P2MRSpendInfo, uint256[]?>();
			var path = FindShortestPath(leaf, paths);
			if (path is null)
				throw new ArgumentException("The leaf was not found in the P2MR tree.", nameof(leaf));
			return new P2MRControlBlock(leaf.Version, path);
		}

		public IEnumerable<P2MRControlBlock> GetControlBlocks(TapScript leaf)
		{
			if (leaf is null)
				throw new ArgumentNullException(nameof(leaf));
			var paths = new Dictionary<P2MRSpendInfo, uint256[]?>();
			FindShortestPath(leaf, paths);
			return EnumerateProofs(leaf, Array.Empty<uint256>(), paths).Distinct();
		}

		private uint256[]? FindShortestPath(TapScript target, Dictionary<P2MRSpendInfo, uint256[]?> paths)
		{
			if (paths.TryGetValue(this, out var path))
				return path;
			if (leaf is not null && leaf == target)
				path = Array.Empty<uint256>();
			else if (left is not null && right is not null)
			{
				var leftPath = left.FindShortestPath(target, paths);
				var rightPath = right.FindShortestPath(target, paths);
				if (leftPath is not null && (rightPath is null || leftPath.Length <= rightPath.Length))
					path = leftPath.Append(right.MerkleRoot).ToArray();
				else if (rightPath is not null)
					path = rightPath.Append(left.MerkleRoot).ToArray();
			}
			paths.Add(this, path);
			return path;
		}

		private IEnumerable<P2MRControlBlock> EnumerateProofs(TapScript target, IEnumerable<uint256> path,
			Dictionary<P2MRSpendInfo, uint256[]?> paths)
		{
			if (paths[this] is null)
				yield break;
			if (leaf is not null && leaf == target)
				yield return new P2MRControlBlock(target.Version, path);
			if (left is not null && right is not null)
			{
				foreach (var proof in left.EnumerateProofs(target, path.Prepend(right.MerkleRoot), paths))
					yield return proof;
				if (left != right)
				{
					foreach (var proof in right.EnumerateProofs(target, path.Prepend(left.MerkleRoot), paths))
						yield return proof;
				}
			}
		}
	}
}
#endif
