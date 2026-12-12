#nullable enable
#if HAS_SPAN
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using NBitcoin.Crypto;

namespace NBitcoin
{
	public sealed class P2MRControlBlock : IEquatable<P2MRControlBlock>
	{
		public const int MaxDepth = 128;
		private const int HashSize = 32;
		private const byte AnnexTag = 0x50;

		public P2MRControlBlock(TapLeafVersion leafVersion, IEnumerable<uint256> merklePath)
		{
			if (((byte)leafVersion & 1) != 0)
				throw new ArgumentException("A leaf version must be even.", nameof(leafVersion));
			if (merklePath is null)
				throw new ArgumentNullException(nameof(merklePath));
			var path = merklePath.Take(MaxDepth + 1).ToArray();
			if (path.Length > MaxDepth || path.Any(hash => hash is null))
				throw new ArgumentException("Invalid P2MR Merkle path.", nameof(merklePath));
			LeafVersion = leafVersion;
			MerklePath = Array.AsReadOnly(path);
		}

		public TapLeafVersion LeafVersion { get; }
		public IReadOnlyList<uint256> MerklePath { get; }

		public static P2MRControlBlock Parse(ReadOnlySpan<byte> bytes) =>
			TryParse(bytes, out var result) ? result : throw new FormatException("Invalid P2MR control block.");

		public static bool TryParse(ReadOnlySpan<byte> bytes, [NotNullWhen(true)] out P2MRControlBlock? controlBlock) =>
			TryParse(bytes, out controlBlock, out _);

		internal static bool TryParse(ReadOnlySpan<byte> bytes, [NotNullWhen(true)] out P2MRControlBlock? controlBlock, out ScriptError error)
		{
			controlBlock = null;
			if (bytes.Length < 1 || bytes.Length > 1 + HashSize * MaxDepth || (bytes.Length - 1) % HashSize != 0)
			{
				error = ScriptError.TaprootWrongControlSize;
				return false;
			}
			if ((bytes[0] & 1) == 0)
			{
				error = ScriptError.P2MRControlBit;
				return false;
			}
			var path = new uint256[(bytes.Length - 1) / HashSize];
			for (var i = 0; i < path.Length; i++)
				path[i] = new uint256(bytes.Slice(1 + i * HashSize, HashSize));
			controlBlock = new P2MRControlBlock((TapLeafVersion)(bytes[0] & 0xfe), path);
			error = ScriptError.OK;
			return true;
		}

		public byte[] ToBytes()
		{
			var bytes = new byte[1 + MerklePath.Count * HashSize];
			bytes[0] = (byte)((byte)LeafVersion | 1);
			for (var i = 0; i < MerklePath.Count; i++)
				MerklePath[i].ToBytes(bytes.AsSpan(1 + i * HashSize, HashSize));
			return bytes;
		}

		public bool Equals(P2MRControlBlock? other) =>
			other is not null && LeafVersion == other.LeafVersion && MerklePath.SequenceEqual(other.MerklePath);

		public override bool Equals(object? obj) => Equals(obj as P2MRControlBlock);

		public override int GetHashCode()
		{
			unchecked
			{
				int hash = (byte)LeafVersion;
				foreach (var sibling in MerklePath)
					hash = hash * 31 + sibling.GetHashCode();
				return hash;
			}
		}

		public uint256 ComputeMerkleRoot(uint256 leafHash)
		{
			if (leafHash is null)
				throw new ArgumentNullException(nameof(leafHash));
			foreach (var sibling in MerklePath)
				leafHash = ComputeBranchHash(leafHash, sibling);
			return leafHash;
		}

		public bool VerifyCommitment(TapScript leaf, uint256 merkleRoot)
		{
			if (leaf is null)
				throw new ArgumentNullException(nameof(leaf));
			return leaf.Version == LeafVersion && ComputeMerkleRoot(leaf.LeafHash) == merkleRoot;
		}

		public WitScript CreateWitness(TapScript leaf, IEnumerable<byte[]> arguments, byte[]? annex = null)
		{
			if (leaf is null)
				throw new ArgumentNullException(nameof(leaf));
			if (arguments is null)
				throw new ArgumentNullException(nameof(arguments));
			if (leaf.Version != LeafVersion)
				throw new ArgumentException("The leaf version does not match the P2MR control block.", nameof(leaf));
			if (annex is not null && (annex.Length == 0 || annex[0] != AnnexTag))
				throw new ArgumentException("An annex must begin with 0x50.", nameof(annex));

			var pushes = new List<byte[]>(arguments) { leaf.Script.ToBytes(), ToBytes() };
			if (annex is not null)
				pushes.Add(annex);
			return new WitScript(pushes);
		}

		internal static uint256 ComputeBranchHash(uint256 left, uint256 right)
		{
			Span<byte> first = stackalloc byte[HashSize];
			Span<byte> second = stackalloc byte[HashSize];
			left.ToBytes(first);
			right.ToBytes(second);
			using var hash = new HashStream { SingleSHA256 = true };
			hash.InitializeTagged("TapBranch");
			if (first.SequenceCompareTo(second) > 0)
			{
				hash.Write(second);
				hash.Write(first);
			}
			else
			{
				hash.Write(first);
				hash.Write(second);
			}
			return hash.GetHash();
		}
	}
}
#endif
