#nullable enable
using System;
using NBitcoin.Crypto;

namespace NBitcoin.Examples
{
	/// <summary>Four-leaf P2MR policy: secp256k1, P-521 or SHRINCS alone, or one leaf that needs all three.
	/// Use new keys for every address, because a spend publishes the keys of its leaf.</summary>
	public sealed class AnyOrAllWallet
	{
		public sealed record Keys(TaprootInternalPubKey Schnorr, P521PublicKey P521, ShrincsPublicKey Shrincs);

		private readonly Keys combined;

		/// <param name="single">Keys that can each spend alone.</param>
		/// <param name="combined">Different keys for the leaf that needs all three signatures.</param>
		public AnyOrAllWallet(Keys single, Keys combined)
		{
			if (single.Schnorr.Equals(combined.Schnorr) || single.P521.Equals(combined.P521) || single.Shrincs.Equals(combined.Shrincs))
				throw new ArgumentException("A combined spend would reveal a key that can spend alone.", nameof(combined));
			this.combined = combined;
			var schnorrLeaf = Leaf(Op.GetPushOp(single.Schnorr.ToBytes()), OpcodeType.OP_CHECKSIG);
			var p521Leaf = Leaf(Op.GetPushOp(single.P521.ToBytes()), OpcodeType.OP_CHECKSIG);
			var shrincsLeaf = Leaf(Op.GetPushOp(single.Shrincs.ToBytes()), OpcodeType.OP_CHECKSIG);
			var combinedLeaf = Leaf(
				Op.GetPushOp(combined.Schnorr.ToBytes()), OpcodeType.OP_CHECKSIGVERIFY,
				Op.GetPushOp(combined.P521.ToBytes()), OpcodeType.OP_CHECKSIGVERIFY,
				Op.GetPushOp(combined.Shrincs.ToBytes()), OpcodeType.OP_CHECKSIG);
			Tree = P2MRSpendInfo.Combine(
				P2MRSpendInfo.Combine(P2MRSpendInfo.FromLeaf(schnorrLeaf), P2MRSpendInfo.FromLeaf(p521Leaf)),
				P2MRSpendInfo.Combine(P2MRSpendInfo.FromLeaf(shrincsLeaf), P2MRSpendInfo.FromLeaf(combinedLeaf)));
			SchnorrPath = Path(schnorrLeaf);
			P521Path = Path(p521Leaf);
			ShrincsPath = Path(shrincsLeaf);
			CombinedPath = Path(combinedLeaf);
		}

		public P2MRSpendInfo Tree { get; }
		public HashcoverSpendPath SchnorrPath { get; }
		public HashcoverSpendPath P521Path { get; }
		public HashcoverSpendPath ShrincsPath { get; }
		public HashcoverSpendPath CombinedPath { get; }

		public TransactionBuilder AddCombinedSpend(TransactionBuilder builder, Coin coin, Key schnorr, P521PrivateKey p521, ShrincsPrivateKey shrincs)
		{
			if (!combined.Equals(new Keys(schnorr.PubKey.TaprootInternalKey, p521.PubKey, shrincs.PubKey)))
				throw new ArgumentException("Expected the three keys of the combined leaf.");
			return builder.AddHashcoverSpend(coin, CombinedPath,
				[ShrincsPublicKey.StatelessSignatureSize, P521PublicKey.SignatureSize, 64], GetCombinedStack, input =>
				{
					input.SignHashcover(CombinedPath, schnorr);
					input.SignHashcover(CombinedPath, p521);
					input.SignHashcover(CombinedPath, shrincs);
				}, ScriptVerify.ShrincsnetHashstone);
		}

		/// <summary>Returns the three signatures in witness order, or null while one is missing.</summary>
		public byte[][]? GetCombinedStack(PSBTInput input) =>
			input.GetHashcoverSignature(CombinedPath, combined.Shrincs) is { } shrincs &&
			input.GetHashcoverSignature(CombinedPath, combined.P521) is { } p521 &&
			input.GetHashcoverSignature(CombinedPath, combined.Schnorr) is { } schnorr
				? [shrincs.ToBytes(), p521.ToBytes(), schnorr.ToBytes()]
				: null;

		private static TapScript Leaf(params Op[] ops) => new(new Script(ops), TapLeafVersion.C2);

		private HashcoverSpendPath Path(TapScript leaf) => HashcoverSpendPath.FromP2MR(leaf, Tree.GetControlBlock(leaf));
	}
}
