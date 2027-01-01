#if HAS_SPAN
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using NBitcoin.Crypto;

namespace NBitcoin
{
	public sealed class HashcoverSpendPath
	{
		private readonly byte[] controlBlock;
		private readonly byte[]? annex;

		private HashcoverSpendPath(TapScript leaf, byte[] controlBlock, bool p2mr, byte[]? annex)
		{
			Leaf = new TapScript(new Script(leaf.Script.ToBytes()), leaf.Version);
			this.controlBlock = controlBlock;
			IsP2MR = p2mr;
			if (annex is not null && (annex.Length == 0 || annex[0] != 0x50))
				throw new ArgumentException("The annex must start with 0x50.", nameof(annex));
			this.annex = annex?.ToArray();
		}

		public TapScript Leaf { get; }
		public bool IsP2MR { get; }
		public byte[] ControlBlockBytes => controlBlock.ToArray();
		public byte[]? Annex => annex?.ToArray();

		public static HashcoverSpendPath FromP2MR(TapScript leaf, P2MRControlBlock controlBlock, byte[]? annex = null)
		{
			if (leaf is null)
				throw new ArgumentNullException(nameof(leaf));
			if (controlBlock is null)
				throw new ArgumentNullException(nameof(controlBlock));
			if (controlBlock.LeafVersion != leaf.Version)
				throw new ArgumentException("The control block must use the script leaf version.", nameof(controlBlock));
			return new HashcoverSpendPath(leaf, controlBlock.ToBytes(), true, annex);
		}

		public static HashcoverSpendPath FromTaproot(TapScript leaf, ControlBlock controlBlock, byte[]? annex = null)
		{
			if (leaf is null)
				throw new ArgumentNullException(nameof(leaf));
			if (controlBlock is null)
				throw new ArgumentNullException(nameof(controlBlock));
			if (controlBlock.LeafVersion != leaf.Version || controlBlock.MerkleBranch.Count > 128)
				throw new ArgumentException("The version or depth of the control block is invalid.", nameof(controlBlock));
			return new HashcoverSpendPath(leaf, controlBlock.ToBytes(), false, annex);
		}

		public bool VerifyCommitment(Script scriptPubKey)
		{
			if (scriptPubKey is null)
				throw new ArgumentNullException(nameof(scriptPubKey));
			if (IsP2MR)
				return BitcoinP2MRAddress.TryGetMerkleRoot(scriptPubKey, out var root) &&
					P2MRControlBlock.TryParse(controlBlock, out var proof) && proof!.VerifyCommitment(Leaf, root!);
			if (PayToTaprootTemplate.Instance.ExtractScriptPubKeyParameters(scriptPubKey) is not TaprootPubKey outputKey)
				return false;
			var taprootProof = ControlBlock.FromSlice(controlBlock);
			var merkleRoot = ScriptEvaluationContext.ComputeTaprootMerkleRoot(controlBlock, Leaf.LeafHash);
			return outputKey.CheckTapTweak(taprootProof.InternalPubKey, merkleRoot, taprootProof.OutputParityIsOdd);
		}

		public WitScript CreateWitness(IEnumerable<byte[]> stack)
		{
			if (stack is null)
				throw new ArgumentNullException(nameof(stack));
			var elements = stack.ToList();
			elements.Add(Leaf.Script.ToBytes());
			elements.Add(controlBlock);
			if (annex is not null)
				elements.Add(annex);
			return new WitScript(elements);
		}

		public TaprootExecutionData CreateExecutionData(int inputIndex, TaprootSigHash sighash = TaprootSigHash.Default,
			uint codeSeparatorPosition = uint.MaxValue)
		{
			if (Leaf.Version is not (TapLeafVersion.C0 or TapLeafVersion.C2))
				throw new InvalidOperationException("Tapscript signing requires a 0xc0 or 0xc2 leaf.");
			if ((uint)sighash > byte.MaxValue)
				throw new ArgumentOutOfRangeException(nameof(sighash));
			var data = new TaprootExecutionData(inputIndex, Leaf.LeafHash)
			{
				TapscriptC2 = Leaf.Version == TapLeafVersion.C2,
				SigHash = sighash,
				CodeseparatorPosition = codeSeparatorPosition,
			};
			if (annex is not null)
			{
				using var hash = new HashStream { SingleSHA256 = true };
				var stream = new BitcoinStream(hash, true);
				var bytes = annex;
				stream.ReadWriteAsVarString(ref bytes);
				data.AnnexHash = hash.GetHash();
			}
			return data;
		}
	}
}
#endif
