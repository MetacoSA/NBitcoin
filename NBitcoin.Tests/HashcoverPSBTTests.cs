#if HAS_SPAN
#nullable enable
using System;
using System.Buffers.Binary;
using System.Linq;
using NBitcoin.Crypto;
using Xunit;

namespace NBitcoin.Tests
{
	[Trait("UnitTest", "UnitTest")]
	public class HashcoverPSBTTests
	{
		private static readonly Network Chain = Bitcoin.Instance.Shrincsnet;
		private const ScriptVerify Flags = ScriptVerify.ShrincsnetHashcover;

		[Theory]
		[InlineData(PSBTVersion.PSBTv0)]
		[InlineData(PSBTVersion.PSBTv2)]
		public void RoundTripsCombinesAndValidatesMixedSignatureWitness(PSBTVersion version)
		{
			using var schnorr = new Key();
			using var shrincs = ShrincsPrivateKey.FromSeed(new byte[48], depth: 2);
			var leaf = new TapScript(new Script(
				Op.GetPushOp(schnorr.PubKey.TaprootInternalKey.ToBytes()), OpcodeType.OP_CHECKSIGVERIFY,
				Op.GetPushOp(shrincs.PubKey.ToBytes()), OpcodeType.OP_CHECKSHRINCS), TapLeafVersion.C0);
			var tree = P2MRSpendInfo.Combine(P2MRSpendInfo.FromLeaf(leaf), P2MRSpendInfo.FromHiddenNode(uint256.One));
			var path = HashcoverSpendPath.FromP2MR(leaf, tree.GetControlBlock(leaf));
			var tx = NewTransaction(tree.ScriptPubKey, out var coin);
			var first = tx.CreatePSBT(Chain, version).AddCoins(coin);
			var second = first.Clone();
			first.Inputs[0].TaprootSighashType = TaprootSigHash.All;
			second.Inputs[0].TaprootSighashType = TaprootSigHash.All;
			first.Inputs[0].AddHashcoverPath(path);
			byte[] prefix = [0xfc, 0x12, .. System.Text.Encoding.ASCII.GetBytes("NBitcoin/Hashcover"), 1, 1];
			var entry = Assert.Single(first.Inputs[0].Unknown);
			Assert.Equal(prefix, entry.Key.Take(prefix.Length));
			Assert.Equal(System.Security.Cryptography.SHA256.HashData(entry.Value), entry.Key.Skip(prefix.Length));
			Assert.Equal(2, entry.Value[0]);
			Assert.Equal(33, BinaryPrimitives.ReadInt32LittleEndian(entry.Value.AsSpan(1)));
			Assert.Equal(leaf.Script.Length, BinaryPrimitives.ReadInt32LittleEndian(entry.Value.AsSpan(5)));
			Assert.Throws<InvalidOperationException>(() => first.Inputs[0].SignHashcover(path, schnorr, TaprootSigHash.Default));

			var schnorrSignature = first.Inputs[0].SignHashcover(path, schnorr);
			var state = new Counter();
			var pqSignature = second.Inputs[0].SignHashcover(path, shrincs, state: state);
			Assert.Equal(1, state.Reservations);
			Assert.Equal(TaprootSigHash.All, pqSignature.SigHash);
			Assert.True(pqSignature.ToBytes().Length < ShrincsPublicKey.StatelessSignatureSize);
			Assert.Equal(pqSignature.ToBytes(), second.Inputs[0].SignHashcover(path, shrincs, state: state).ToBytes());
			Assert.Equal(1, state.Reservations);
			second = PSBT.Parse(second.ToBase64(), Chain);
			var combined = first.CombineHashcover(second, Flags);
			Assert.Single(first.Inputs[0].GetHashcoverPaths());
			var loadedPath = Assert.Single(combined.Inputs[0].GetHashcoverPaths());
			Assert.Equal(path.ControlBlockBytes, loadedPath.ControlBlockBytes);
			Assert.Equal(leaf.Script, loadedPath.Leaf.Script);

			var input = combined.Inputs[0];
			var normal = input.GetHashcoverSignature(loadedPath, schnorr.PubKey.TaprootInternalKey)!.ToBytes();
			var pq = input.GetHashcoverSignature(loadedPath, shrincs.PubKey)!.ToBytes();
			Assert.Equal(schnorrSignature.ToBytes(), normal);
			Assert.Equal(pqSignature.ToBytes(), pq);
			Assert.Throws<InvalidOperationException>(() => input.FinalizeHashcover(loadedPath, [normal, pq], Flags));
			Assert.False(input.IsFinalized());
			var witness = path.CreateWitness([pq, normal]);
			int estimate = tx.EstimateHashcoverVirtualSize(new System.Collections.Generic.Dictionary<int, WitScript> { [0] = witness });
			input.FinalizeHashcover(loadedPath, [pq, normal], Flags);
			Assert.True(input.IsFinalized());
			Assert.Empty(input.Unknown);
			var finished = PSBT.Parse(combined.ToBase64(), Chain).ExtractHashcoverTransaction(Flags);
			Assert.Equal(witness, finished.Inputs[0].WitScript);
			Assert.Equal(estimate, finished.GetVirtualSize());

			var invalid = combined.Clone();
			var mutated = pq.ToArray();
			mutated[5] ^= 1;
			invalid.Inputs[0].FinalScriptWitness = path.CreateWitness([mutated, normal]);
			Assert.Throws<InvalidOperationException>(() => invalid.ExtractHashcoverTransaction(Flags));
			Assert.Throws<FormatException>(() => first.CombineHashcover(invalid, Flags));
			Assert.Throws<ArgumentException>(() => combined.CombineHashcover(invalid, Flags));
		}

		[Fact]
		public void RejectsUnknownPathsMalformedMetadataAndConflictingPrevouts()
		{
			using var key = new Key();
			var leaf = new TapScript(new Script(Op.GetPushOp(key.PubKey.TaprootInternalKey.ToBytes()), OpcodeType.OP_CHECKSIG), TapLeafVersion.C0);
			var tree = P2MRSpendInfo.FromLeaf(leaf);
			var path = HashcoverSpendPath.FromP2MR(leaf, tree.GetControlBlock(leaf));
			var tx = NewTransaction(tree.ScriptPubKey, out var coin);
			var psbt = tx.CreatePSBT(Chain).AddCoins(coin);
			var defaultSignature = psbt.Inputs[0].SignHashcover(path, key);

			var badCoin = psbt.Clone();
			badCoin.Inputs[0].WitnessUtxo = new TxOut(coin.Amount + Money.Satoshis(1), coin.ScriptPubKey);
			Assert.Throws<ArgumentException>(() => psbt.CombineHashcover(badCoin));
			var badPath = PSBT.Load(psbt.ToBytes(), Chain);
			var pathKey = badPath.Inputs[0].Unknown.Keys.Single(k => k[20] == 1);
			badPath.Inputs[0].Unknown[pathKey][1] ^= 1;
			Assert.Throws<FormatException>(() => badPath.Inputs[0].GetHashcoverPaths());
			Assert.Throws<ArgumentException>(() => psbt.CombineHashcover(badPath));
			var orphan = psbt.Clone();
			orphan.Inputs[0].Unknown.Remove(pathKey);
			var bare = tx.CreatePSBT(Chain).AddCoins(coin);
			Assert.Throws<FormatException>(() => bare.CombineHashcover(orphan));
			bare.Inputs[0].FinalizeHashcover(path, [defaultSignature.ToBytes()]);
			var declared = tx.CreatePSBT(Chain).AddCoins(coin);
			declared.Inputs[0].TaprootSighashType = TaprootSigHash.All;
			Assert.Throws<InvalidOperationException>(() => declared.Inputs[0].FinalizeHashcover(path, [defaultSignature.ToBytes()]));
			Assert.Throws<FormatException>(() => declared.CombineHashcover(bare));

			var unrelated = new TapScript(new Script(OpcodeType.OP_TRUE), TapLeafVersion.C0);
			var unrelatedTree = P2MRSpendInfo.FromLeaf(unrelated);
			var unrelatedPath = HashcoverSpendPath.FromP2MR(unrelated, unrelatedTree.GetControlBlock(unrelated));
			Assert.Throws<InvalidOperationException>(() => psbt.Inputs[0].AddHashcoverPath(unrelatedPath));
			Assert.Throws<ArgumentException>(() => psbt.Inputs[0].FinalizeHashcover(path, [], ScriptVerify.Standard));

			var success = new TapScript(new Script((OpcodeType)0xbb), TapLeafVersion.C0);
			var successTree = P2MRSpendInfo.FromLeaf(success);
			var successPath = HashcoverSpendPath.FromP2MR(success, successTree.GetControlBlock(success));
			var successTx = NewTransaction(successTree.ScriptPubKey, out var successCoin);
			var successPsbt = successTx.CreatePSBT(Chain).AddCoins(successCoin);
			Assert.Throws<InvalidOperationException>(() => successPsbt.Inputs[0].FinalizeHashcover(successPath, []));
		}

		[Fact]
		public void BuildsAndSizesMultipleInputTypes()
		{
			using var normalKey = new Key();
			using var shrincs = ShrincsPrivateKey.FromSeed(new byte[48], depth: 2);
			var leaf = new TapScript(new Script(Op.GetPushOp(shrincs.PubKey.ToBytes()), OpcodeType.OP_CHECKSHRINCS), TapLeafVersion.C0);
			var tree = P2MRSpendInfo.Combine(P2MRSpendInfo.FromLeaf(leaf), P2MRSpendInfo.FromHiddenNode(uint256.One));
			var path = HashcoverSpendPath.FromP2MR(leaf, tree.GetControlBlock(leaf));
			var coin = new Coin(new OutPoint(uint256.One, 0), new TxOut(Money.Satoshis(100_000), tree.ScriptPubKey));
			var ordinary = new Coin(new OutPoint(new uint256(2), 0), new TxOut(Money.Satoshis(100_000), normalKey.PubKey.WitHash.ScriptPubKey));
			var builder = Chain.CreateTransactionBuilder()
				.AddHashcoverSpend(coin, path, shrincs, scriptVerify: Flags)
				.AddCoins(ordinary)
				.AddKeys(normalKey)
				.Send(normalKey.PubKey.WitHash, Money.Satoshis(120_000))
				.SetChange(tree.ScriptPubKey)
				.SendEstimatedFees(new FeeRate(2m));
			var tx = builder.BuildTransaction(true);
			Assert.Equal(2, tx.Inputs.Count);
			var pq = tx.Inputs.Single(input => input.PrevOut == coin.Outpoint);
			Assert.Equal(ShrincsPublicKey.StatelessSignatureSize, pq.WitScript.GetUnsafePush(0).Length);
			Assert.Equal(3, pq.WitScript.PushCount);
			Assert.Equal(2, tx.Inputs.Single(input => input.PrevOut == ordinary.Outpoint).WitScript.PushCount);
			int estimated = builder.EstimateSize(tx, true);
			Assert.InRange(estimated - tx.GetVirtualSize(), 0, 2);
			Assert.True(tx.GetFee([coin, ordinary]) >= new FeeRate(2m).GetFee(tx.GetVirtualSize()));

			var prevouts = tx.Inputs.Select(input => input.PrevOut == coin.Outpoint ? coin.TxOut : ordinary.TxOut).ToArray();
			var validator = tx.CreateValidator(prevouts);
			validator.ScriptVerify = Flags;
			Assert.All(validator.ValidateInputs(), result => Assert.Null(result.Error));
			Assert.True(builder.Verify(tx, out var errors), string.Join(Environment.NewLine, errors.Select(error => error.ToString())));
			var referencePolicy = builder.StandardTransactionPolicy.Clone();
			referencePolicy.ScriptVerify = ScriptVerify.Hashcover;
			Assert.Contains(referencePolicy.Check(tx, tx.Inputs.Select(input => input.PrevOut == coin.Outpoint ? coin : ordinary).ToArray()),
				error => error is NBitcoin.Policy.InputPolicyError && error.ToString().Contains("Nonstandard tapscript witness stack element size"));
			var customProfile = Flags & ~ScriptVerify.DerSig;
			referencePolicy.ScriptVerify = customProfile;
			Assert.True(Policy.HashcoverWitnessPolicy.IsStandard(coin.ScriptPubKey, pq.WitScript, customProfile));
			Assert.Empty(referencePolicy.Check(tx, tx.Inputs.Select(input => input.PrevOut == coin.Outpoint ? coin : ordinary).ToArray()));

			var psbt = builder.BuildPSBT(sign: true, PSBTVersion.PSBTv2);
			PSBTInput pqInput = psbt.Inputs.Single(input => input.PrevOut == coin.Outpoint);
			Assert.Single(pqInput.GetHashcoverPaths());
			Assert.NotNull(pqInput.GetHashcoverSignature(path, shrincs.PubKey));
			builder.FinalizePSBT(psbt);
			Assert.True(pqInput.IsFinalized());
			Assert.Empty(pqInput.Unknown);
			Assert.Equal(2, psbt.ExtractHashcoverTransaction(Flags).Inputs.Count);
		}

		[Theory]
		[InlineData(PSBTVersion.PSBTv0, 33)]
		[InlineData(PSBTVersion.PSBTv2, 255)]
		public void HashstoneC2RoundTripsTheBip363Index(PSBTVersion version, int depth)
		{
			using var key = ShrincsPrivateKey.FromSeed(new byte[48], depth: depth);
			var leaf = new TapScript(new Script(Op.GetPushOp(key.PubKey.ToBytes()), OpcodeType.OP_CHECKSIG), TapLeafVersion.C2);
			var tree = P2MRSpendInfo.FromLeaf(leaf);
			var path = HashcoverSpendPath.FromP2MR(leaf, tree.GetControlBlock(leaf));
			var tx = NewTransaction(tree.ScriptPubKey, out var coin);
			var input = tx.CreatePSBT(Chain, version).AddCoins(coin).Inputs[0];
			var state = new Counter(depth - 1);
			var signature = input.SignHashcover(path, key, state: state);
			Assert.Equal(depth, state.Reservations);
			Assert.Equal(531 + 4 + 16 * depth, signature.Length);
			Assert.False(ShrincsTransactionSignature.TryParse(signature.ToBytes(), out _));
			Assert.True(ShrincsTransactionSignature.TryParse(signature.ToBytes(), TapLeafVersion.C2, out var parsed));
			Assert.Equal(((byte)(255 - depth), 1UL), parsed.StatefulLeaf!.Value);
			var restored = PSBT.Load(input.PSBT.ToBytes(), Chain).Inputs[0];
			Assert.Equal(signature.ToBytes(), restored.GetHashcoverSignature(path, key.PubKey)!.ToBytes());
			restored.FinalizeHashcover(path, [signature.ToBytes()], ScriptVerify.ShrincsnetHashstone);
			Assert.Equal(path.CreateWitness([signature.ToBytes()]),
				restored.PSBT.ExtractHashcoverTransaction(ScriptVerify.ShrincsnetHashstone).Inputs[0].WitScript);
		}

		[Fact]
		public void SupportsTaprootHashcoverWithAnnexAndCodeSeparator()
		{
			using var shrincs = ShrincsPrivateKey.FromSeed(new byte[48], depth: 1);
			using var internalKey = new Key();
			var leaf = new TapScript(new Script(OpcodeType.OP_CODESEPARATOR, Op.GetPushOp(shrincs.PubKey.ToBytes()),
				OpcodeType.OP_CHECKSHRINCS), TapLeafVersion.C0);
			var tree = new TaprootBuilder().AddLeaf(0, leaf).Finalize(internalKey.PubKey.TaprootInternalKey);
			var path = HashcoverSpendPath.FromTaproot(leaf, tree.GetControlBlock(leaf), [0x50, 0xab]);
			var tx = NewTransaction(tree.OutputPubKey.ScriptPubKey, out var coin);
			var input = tx.CreatePSBT(Chain).AddCoins(coin).Inputs[0];
			var signature = input.SignHashcover(path, shrincs, TaprootSigHash.Single | TaprootSigHash.AnyoneCanPay, 0);
			Assert.Null(input.GetHashcoverSignature(path, shrincs.PubKey));
			var alteredPath = HashcoverSpendPath.FromTaproot(leaf, tree.GetControlBlock(leaf), [0x50, 0xac]);
			Assert.Throws<InvalidOperationException>(() => input.FinalizeHashcover(alteredPath, [signature.ToBytes()], Flags));
			input.FinalizeHashcover(path, [signature.ToBytes()], Flags);
			var signed = input.PSBT.ExtractHashcoverTransaction(Flags);
			Assert.Equal(path.CreateWitness([signature.ToBytes()]), signed.Inputs[0].WitScript);
			var policy = new NBitcoin.Policy.StandardTransactionPolicy { ScriptVerify = Flags };
			Assert.Contains(policy.Check(signed, [coin]), error => error.ToString().Contains("Witness annexes are nonstandard"));
			Assert.False(Policy.HashcoverWitnessPolicy.IsStandard(coin.ScriptPubKey, signed.Inputs[0].WitScript, Flags));
			policy.ScriptVerify = ScriptVerify.Standard;
			Assert.DoesNotContain(policy.Check(signed, [coin]), error => error.ToString().Contains("Witness annexes are nonstandard"));
		}

		private static Transaction NewTransaction(Script spentScript, out Coin coin)
		{
			coin = new Coin(new OutPoint(uint256.One, 0), new TxOut(Money.Satoshis(100_000), spentScript));
			using var key = new Key();
			var tx = Chain.CreateTransaction();
			tx.Inputs.Add(coin.Outpoint);
			tx.Outputs.Add(Money.Satoshis(90_000), key.PubKey.WitHash.ScriptPubKey);
			return tx;
		}

		private sealed class Counter(int start = 0) : IShrincsState
		{
			public int Reservations { get; private set; } = start;
			public int? ReserveLeaf(ShrincsPublicKey key, int leafCount) => Reservations++;
		}
	}
}
#endif
