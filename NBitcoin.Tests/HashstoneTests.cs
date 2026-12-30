#if HAS_SPAN
#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using NBitcoin.Crypto;
using NBitcoin.DataEncoders;
using Newtonsoft.Json.Linq;
using Xunit;

namespace NBitcoin.Tests
{
	[Trait("UnitTest", "UnitTest")]
	public class HashstoneTests
	{
		private static readonly Network Chain = Bitcoin.Instance.Shrincsnet;
		private const ScriptVerify Flags = ScriptVerify.Hashstone;

		[Theory]
		[InlineData(0, new[] { 132 }, new[] { ScriptError.P521Sig })]
		[InlineData(1, new[] { 5777, 132, 64 }, new[] { ScriptError.ShrincsSig, ScriptError.P521Sig, ScriptError.SchnorrSig })]
		public void ValidatesSpendsMinedOnTheRetiredShrincsnet(int index, int[] signatureSizes, ScriptError[] errors)
		{
			const ScriptVerify historical = ScriptVerify.ShrincsnetHashcover | ScriptVerify.P521;
			string text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "data", "p521", "shrincsnet-spends.json")).Replace("\r\n", "\n");
			Assert.Equal("a48c7ef32a561bf428974c6b4729931533c367f9196e39b3eae82d5e827e1890",
				Encoders.Hex.EncodeData(SHA256.HashData(Encoding.UTF8.GetBytes(text))));
			var spend = JArray.Parse(text)[index];
			var tx = Transaction.Parse((string)spend["tx"]!, Chain);
			Assert.Equal((string)spend["txid"]!, tx.GetHash().ToString());
			var prevout = new TxOut();
			prevout.FromBytes(Encoders.Hex.DecodeData((string)spend["prevout"]!));

			var witness = tx.Inputs[0].WitScript;
			Assert.Equal(signatureSizes, witness.Pushes.SkipLast(2).Select(signature => signature.Length));
			Assert.Null(Validate(tx, historical));
			Assert.True(Policy.HashcoverWitnessPolicy.IsStandard(prevout.ScriptPubKey, witness, historical));
			for (int i = 0; i < errors.Length; i++)
			{
				var altered = tx.Clone();
				altered.Inputs[0].WitScript.GetUnsafePush(i)[^1] ^= 1;
				Assert.Equal(errors[i], Validate(altered, historical));
			}

			ScriptError? Validate(Transaction candidate, ScriptVerify flags)
			{
				var validator = candidate.CreateValidator(new[] { prevout });
				validator.ScriptVerify = flags;
				return validator.ValidateInput(0).Error;
			}
		}

		[Fact]
		public void P521TransactionSignaturesUseKeyVersionFourAndAllSighashes()
		{
			var (tx, prevouts) = Fixture();
			using var key = P521PrivateKey.FromBytes(FromVectorSecret());
			var script = new Script([66, .. key.PubKey.ToBytes(), (byte)OpcodeType.OP_CHECKSIG]);
			var data = new TaprootExecutionData(1, new TapScript(script, TapLeafVersion.C0).LeafHash)
			{
				AnnexHash = new uint256(Enumerable.Repeat((byte)0x42, 32).ToArray()),
				CodeseparatorPosition = 0
			};
			foreach (byte hashType in new byte[] { 0, 1, 2, 3, 0x81, 0x82, 0x83 })
			{
				data.SigHash = (TaprootSigHash)hashType;
				var signature = P521TransactionSignature.Sign(key, tx, prevouts, data);
				Assert.Equal(hashType == 0 ? 132 : 133, signature.Length);
				Assert.Equal((TaprootSigHash)hashType, signature.SigHash);
				Assert.True(signature.Verify(key.PubKey, tx, prevouts, data));
				data.SigHash = TaprootSigHash.Default;
				Assert.True(P521TransactionSignature.Parse(signature.ToBytes()).Verify(key.PubKey, tx, prevouts, data));
			}
			Assert.Equal(0x04, P521TransactionSignature.KeyVersion);
			Assert.False(P521TransactionSignature.TryParse(new byte[131], out _));
			Assert.False(P521TransactionSignature.TryParse(new byte[134], out _));
			Assert.False(P521TransactionSignature.TryParse([.. new byte[132], 0], out _));
		}

		[Theory]
		[InlineData(PSBTVersion.PSBTv0)]
		[InlineData(PSBTVersion.PSBTv2)]
		public void PsbtSupportsHybridP521AndShrincsSpend(PSBTVersion version)
		{
			using var p521 = P521PrivateKey.FromBytes(FromVectorSecret());
			using var shrincs = ShrincsPrivateKey.FromSeed(new byte[48], depth: 1);
			var leaf = new TapScript(new Script([
				P521PublicKey.Size, .. p521.PubKey.ToBytes(), (byte)OpcodeType.OP_CHECKSIGVERIFY,
				ShrincsPublicKey.Size, .. shrincs.PubKey.ToBytes(), (byte)OpcodeType.OP_CHECKSHRINCS]), TapLeafVersion.C0);
			var tree = P2MRSpendInfo.Combine(P2MRSpendInfo.FromLeaf(leaf), P2MRSpendInfo.FromHiddenNode(uint256.One));
			var path = HashcoverSpendPath.FromP2MR(leaf, tree.GetControlBlock(leaf));
			var tx = NewTransaction(tree.ScriptPubKey, out var coin);
			var first = tx.CreatePSBT(Chain, version).AddCoins(coin);
			var second = first.Clone();
			first.Inputs[0].TaprootSighashType = TaprootSigHash.All;
			second.Inputs[0].TaprootSighashType = TaprootSigHash.All;
			first.Inputs[0].AddHashcoverPath(path);

			var p521Signature = first.Inputs[0].SignHashcover(path, p521);
			var shrincsSignature = second.Inputs[0].SignHashcover(path, shrincs);
			first = PSBT.Parse(first.ToBase64(), Chain);
			second = PSBT.Parse(second.ToBase64(), Chain);
			var combined = first.CombineHashcover(second, Flags);
			var loadedPath = Assert.Single(combined.Inputs[0].GetHashcoverPaths());
			Assert.Equal(path.ControlBlockBytes, loadedPath.ControlBlockBytes);
			Assert.Equal(p521Signature.ToBytes(), combined.Inputs[0].GetHashcoverSignature(loadedPath, p521.PubKey)!.ToBytes());
			Assert.Equal(shrincsSignature.ToBytes(), combined.Inputs[0].GetHashcoverSignature(loadedPath, shrincs.PubKey)!.ToBytes());

			combined.Inputs[0].FinalizeHashcover(loadedPath, [shrincsSignature.ToBytes(), p521Signature.ToBytes()], Flags);
			var finished = PSBT.Parse(combined.ToBase64(), Chain).ExtractHashcoverTransaction(Flags);
			Assert.Equal(path.CreateWitness([shrincsSignature.ToBytes(), p521Signature.ToBytes()]), finished.Inputs[0].WitScript);
			Assert.Equal(4, finished.Inputs[0].WitScript.PushCount);
		}

		[Fact]
		public void BuilderAndPolicySupportP521()
		{
			using var p521 = P521PrivateKey.FromBytes(FromVectorSecret());
			using var recipient = new Key();
			var leaf = new TapScript(new Script([
				P521PublicKey.Size, .. p521.PubKey.ToBytes(), (byte)OpcodeType.OP_CHECKSIG]), TapLeafVersion.C0);
			var tree = P2MRSpendInfo.FromLeaf(leaf);
			var path = HashcoverSpendPath.FromP2MR(leaf, tree.GetControlBlock(leaf));
			var coin = new Coin(new OutPoint(uint256.One, 0), new TxOut(Money.Satoshis(100_000), tree.ScriptPubKey));
			var tx = Chain.CreateTransactionBuilder()
				.AddHashcoverSpend(coin, path, p521, scriptVerify: Flags)
				.Send(recipient.PubKey.WitHash, Money.Satoshis(60_000))
				.SetChange(tree.ScriptPubKey)
				.SendEstimatedFees(new FeeRate(2m))
				.BuildTransaction(true);

			var validator = tx.CreateValidator(new[] { coin.TxOut });
			validator.ScriptVerify = Flags;
			Assert.Null(validator.ValidateInput(0).Error);
			Assert.True(Policy.HashcoverWitnessPolicy.IsStandard(tree.ScriptPubKey, tx.Inputs[0].WitScript, Flags));
			Assert.True(tx.GetFee(new[] { coin }) >= new FeeRate(2m).GetFee(tx.GetVirtualSize()));
			var oversized = path.CreateWitness([new byte[P521PublicKey.SignatureSize + 2]]);
			Assert.False(Policy.HashcoverWitnessPolicy.IsStandard(tree.ScriptPubKey, oversized, Flags));
			Assert.True(Policy.HashcoverWitnessPolicy.IsStandard(tree.ScriptPubKey, path.CreateWitness([new byte[133]]), Flags));
		}

		[Fact]
		public void RelayPolicySeparatesP521AndShrincsLimits()
		{
			using var p521 = P521PrivateKey.FromBytes(FromVectorSecret());
			var p521Script = new Script([
				P521PublicKey.Size, .. p521.PubKey.ToBytes(), (byte)OpcodeType.OP_CHECKSIG
			]);
			var p521Leaf = new TapScript(p521Script, TapLeafVersion.C0);
			var p521Tree = P2MRSpendInfo.FromLeaf(p521Leaf);
			var p521Path = HashcoverSpendPath.FromP2MR(p521Leaf, p521Tree.GetControlBlock(p521Leaf));
			Assert.False(Policy.HashcoverWitnessPolicy.IsStandard(p521Tree.ScriptPubKey, p521Path.CreateWitness([new byte[81]]), ScriptVerify.Hashcover));
			Assert.False(Policy.HashcoverWitnessPolicy.IsStandard(p521Tree.ScriptPubKey, p521Path.CreateWitness([new byte[134]]), Flags));
			Assert.True(Policy.HashcoverWitnessPolicy.IsStandard(p521Tree.ScriptPubKey, p521Path.CreateWitness([new byte[133]]), Flags));

			var loose66 = new TapScript(new Script([
				Op.GetPushOp(new byte[P521PublicKey.Size]), OpcodeType.OP_DROP, OpcodeType.OP_TRUE
			]), TapLeafVersion.C0);
			var looseTree = P2MRSpendInfo.FromLeaf(loose66);
			var loosePath = HashcoverSpendPath.FromP2MR(loose66, looseTree.GetControlBlock(loose66));
			Assert.False(Policy.HashcoverWitnessPolicy.IsStandard(looseTree.ScriptPubKey, loosePath.CreateWitness([new byte[81]]), Flags));

			var shrincsScript = new Script([
				Op.GetPushOp(new byte[ShrincsPublicKey.Size]), OpcodeType.OP_CHECKSHRINCS
			]);
			var shrincsLeaf = new TapScript(shrincsScript, TapLeafVersion.C0);
			var shrincsTree = P2MRSpendInfo.FromLeaf(shrincsLeaf);
			var shrincsPath = HashcoverSpendPath.FromP2MR(shrincsLeaf, shrincsTree.GetControlBlock(shrincsLeaf));
			Assert.True(Policy.HashcoverWitnessPolicy.IsStandard(shrincsTree.ScriptPubKey, shrincsPath.CreateWitness([new byte[5778]]), Flags));
			Assert.False(Policy.HashcoverWitnessPolicy.IsStandard(shrincsTree.ScriptPubKey, shrincsPath.CreateWitness([new byte[5779]]), Flags));
			Assert.False(Policy.HashcoverWitnessPolicy.IsStandard(shrincsTree.ScriptPubKey, shrincsPath.CreateWitness([new byte[81]]), ScriptVerify.Hashcover));
		}

		[Fact]
		public void DescriptorParsesP521Leaf()
		{
			using var p521 = P521PrivateKey.FromBytes(FromVectorSecret());
			string p521Hex = Encoders.Hex.EncodeData(p521.PubKey.ToBytes());
			string hidden = new uint256(Enumerable.Repeat((byte)0x11, 32).ToArray()).ToString();
			var descriptor = HashcoverDescriptor.Parse($"mr({{p521({p521Hex}),hidden({hidden})}})", Chain, requireChecksum: false);
			var tree = descriptor.Derive();
			var p521Leaf = new TapScript(new Script([
				P521PublicKey.Size, .. p521.PubKey.ToBytes(), (byte)OpcodeType.OP_CHECKSIG]), TapLeafVersion.C0);
			var expected = P2MRSpendInfo.Combine(P2MRSpendInfo.FromLeaf(p521Leaf),
				P2MRSpendInfo.FromHiddenNode(new uint256(Enumerable.Repeat((byte)0x11, 32).ToArray())));
			Assert.Equal(expected.MerkleRoot, tree.MerkleRoot);
			Assert.Equal(expected.GetAddress(Chain).ToString(), tree.GetAddress(Chain).ToString());
			Assert.Throws<FormatException>(() => HashcoverDescriptor.Parse("mr(p521(00))", Chain));
		}

		private static byte[] FromVectorSecret()
		{
			var secret = new byte[66];
			secret[^1] = 3;
			return secret;
		}

		private static (Transaction Tx, PrecomputedTransactionData Prevouts) Fixture()
		{
			var tx = Transaction.Parse(
				"020000000211111111111111111111111111111111111111111111111111111111111111110100000000feffffff" +
				"222222222222222222222222222222222222222222222222222222222222222202000000006400000002" +
				"e8030000000000001600143333333333333333333333333333333333333333d007000000000000" +
				"22512044444444444444444444444444444444444444444444444444444444444444442a000000",
				Network.RegTest);
			return (tx, tx.PrecomputeTransactionData(new TxOut[]
			{
				new(Money.Satoshis(4500), new Script([0x52, 0x20, .. Enumerable.Repeat((byte)0x55, 32)])),
				new(Money.Satoshis(5600), new Script([0x52, 0x20, .. Enumerable.Repeat((byte)0x66, 32)]))
			}));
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
	}
}
#endif
