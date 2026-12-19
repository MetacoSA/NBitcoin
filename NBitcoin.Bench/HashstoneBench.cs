#if HAS_SPAN
using System;
using BenchmarkDotNet.Attributes;
using NBitcoin.Crypto;

namespace NBitcoin.Bench
{
	[MemoryDiagnoser]
	public class HashstoneBench
	{
		private Script scriptPubKey = null!;
		private TransactionChecker hybrid = null!;

		[GlobalSetup]
		public void Setup()
		{
			var secret = new byte[P521PrivateKey.Size];
			secret[^1] = 3;
			using var p521 = P521PrivateKey.FromBytes(secret);
			using var shrincs = ShrincsPrivateKey.FromSeed(new byte[48], depth: 1);
			var leaf = new TapScript(new Script([
				P521PublicKey.Size, .. p521.PubKey.ToBytes(), (byte)OpcodeType.OP_CHECKSIGVERIFY,
				ShrincsPublicKey.Size, .. shrincs.PubKey.ToBytes(), (byte)OpcodeType.OP_CHECKSHRINCS]), TapLeafVersion.C0);
			var tree = P2MRSpendInfo.Combine(P2MRSpendInfo.FromLeaf(leaf), P2MRSpendInfo.FromHiddenNode(uint256.One));
			scriptPubKey = tree.ScriptPubKey;
			var prevout = new TxOut(Money.Satoshis(100_000), scriptPubKey);
			var tx = Network.RegTest.CreateTransaction();
			tx.Version = 2;
			tx.Inputs.Add(new OutPoint(uint256.One, 0));
			tx.Outputs.Add(Money.Satoshis(99_000), new Script(OpcodeType.OP_TRUE));
			var cache = tx.PrecomputeTransactionData(new[] { prevout });
			var execution = new TaprootExecutionData(0, leaf.LeafHash);
			var p521Signature = P521TransactionSignature.Sign(p521, tx, cache, execution);
			var shrincsSignature = ShrincsTransactionSignature.Sign(shrincs, tx, cache, execution);
			var spend = tx.Clone();
			spend.Inputs[0].WitScript = tree.GetControlBlock(leaf).CreateWitness(leaf,
				[shrincsSignature.ToBytes(), p521Signature.ToBytes()]);
			hybrid = new TransactionChecker(spend, 0, prevout, cache);
			if (!Verify())
				throw new InvalidOperationException("Hashstone benchmark failed to verify its fixture.");
		}

		[Benchmark]
		public bool Verify() => new ScriptEvaluationContext { ScriptVerify = ScriptVerify.Hashstone }
			.VerifyScript(Script.Empty, scriptPubKey, hybrid);
	}
}
#endif
