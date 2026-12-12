using System;
using BenchmarkDotNet.Attributes;
using NBitcoin.Crypto;

namespace NBitcoin.Bench
{
	[MemoryDiagnoser]
	public class HashcoverBench
	{
		private Script scriptPubKey = null!;
		private TransactionChecker schnorr = null!;
		private TransactionChecker stateful = null!;
		private TransactionChecker stateless = null!;

		[GlobalSetup]
		public void Setup()
		{
			var schnorrSeed = new byte[32];
			schnorrSeed[31] = 1;
			using var schnorrKey = new Key(schnorrSeed);
			using var pqKey = ShrincsPrivateKey.FromSeed(new byte[48], depth: 1);

			var schnorrLeaf = new TapScript(new Script([32, .. schnorrKey.PubKey.TaprootInternalKey.ToBytes(),
				(byte)OpcodeType.OP_CHECKSIG]), TapLeafVersion.C0);
			var shrincsLeaf = new TapScript(new Script([ShrincsPublicKey.Size, .. pqKey.PubKey.ToBytes(),
				(byte)OpcodeType.OP_CHECKSHRINCS]), TapLeafVersion.C0);
			var tree = P2MRSpendInfo.Combine(P2MRSpendInfo.FromLeaf(schnorrLeaf), P2MRSpendInfo.FromLeaf(shrincsLeaf));
			scriptPubKey = tree.ScriptPubKey;

			var prevout = new TxOut(Money.Satoshis(100_000), scriptPubKey);
			var tx = Network.RegTest.CreateTransaction();
			tx.Version = 2;
			tx.Inputs.Add(new OutPoint(uint256.One, 0));
			tx.Outputs.Add(Money.Satoshis(99_000), new Script(OpcodeType.OP_TRUE));
			var cache = tx.PrecomputeTransactionData(new[] { prevout });
			var schnorrData = new TaprootExecutionData(0, schnorrLeaf.LeafHash);
			var shrincsData = new TaprootExecutionData(0, shrincsLeaf.LeafHash);
			schnorr = Checker(schnorrLeaf, schnorrKey.SignTaprootScriptSpend(tx.GetSignatureHashTaproot(cache, schnorrData)).ToBytes());
			stateful = Checker(shrincsLeaf, ShrincsTransactionSignature.Sign(pqKey, tx, cache, shrincsData, new BenchCounter()).ToBytes());
			stateless = Checker(shrincsLeaf, ShrincsTransactionSignature.Sign(pqKey, tx, cache, shrincsData).ToBytes());

			if (!VerifySchnorr() || !VerifyStatefulShrincs() || !VerifyStatelessShrincs())
				throw new InvalidOperationException("Hashcover benchmark failed to verify a fixture.");

			TransactionChecker Checker(TapScript leaf, byte[] signature)
			{
				var spend = tx.Clone();
				spend.Inputs[0].WitScript = tree.GetControlBlock(leaf).CreateWitness(leaf, [signature]);
				return new TransactionChecker(spend, 0, prevout, cache);
			}
		}

		[Benchmark(Baseline = true)]
		public bool VerifySchnorr() => Verify(schnorr);

		[Benchmark]
		public bool VerifyStatefulShrincs() => Verify(stateful);

		[Benchmark]
		public bool VerifyStatelessShrincs() => Verify(stateless);

		private bool Verify(TransactionChecker checker) => new ScriptEvaluationContext { ScriptVerify = ScriptVerify.Hashcover }
			.VerifyScript(Script.Empty, scriptPubKey, checker);

		private sealed class BenchCounter : IShrincsState
		{
			public int? ReserveLeaf(ShrincsPublicKey publicKey, int leafCount) => 0;
		}
	}
}
