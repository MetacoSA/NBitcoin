#if HAS_SPAN
#nullable enable
using System;
using System.Linq;
using NBitcoin.Crypto;
using NBitcoin.DataEncoders;
using NBitcoin.Examples;
using Xunit;

namespace NBitcoin.Tests
{
	[Trait("UnitTest", "UnitTest")]
	public sealed class AnyOrAllWalletTests : IDisposable
	{
		private const ScriptVerify Flags = ScriptVerify.ShrincsnetHashstone;
		private const ScriptVerify Consensus = ScriptVerify.Consensus | ScriptVerify.P2MR | ScriptVerify.TapscriptC2;
		private static readonly Network Chain = Bitcoin.Instance.Shrincsnet;
		private readonly Key schnorr = new(Secret(32, 1));
		private readonly Key allSchnorr = new(Secret(32, 2));
		private readonly P521PrivateKey p521 = P521PrivateKey.FromBytes(Secret(66, 1));
		private readonly P521PrivateKey allP521 = P521PrivateKey.FromBytes(Secret(66, 2));
		private readonly ShrincsPrivateKey shrincs = ShrincsPrivateKey.FromSeed(Secret(48, 1), depth: 1);
		private readonly ShrincsPrivateKey allShrincs = ShrincsPrivateKey.FromSeed(Secret(48, 2), depth: 1);
		private readonly AnyOrAllWallet wallet;
		private readonly Coin coin;

		public AnyOrAllWalletTests()
		{
			wallet = new AnyOrAllWallet(new(schnorr.PubKey.TaprootInternalKey, p521.PubKey, shrincs.PubKey),
				new(allSchnorr.PubKey.TaprootInternalKey, allP521.PubKey, allShrincs.PubKey));
			coin = new Coin(new OutPoint(uint256.One, 0), new TxOut(Money.Satoshis(100_000), wallet.Tree.ScriptPubKey));
		}

		[Fact]
		public void EachKeySpendsAloneAndAllThreeSpendTogether()
		{
			var rate = new FeeRate(2m);
			Assert.Throws<ArgumentException>(() => Chain.CreateTransactionBuilder()
				.AddHashcoverSpend(coin, wallet.ShrincsPath, shrincs, scriptVerify: ScriptVerify.Hashcover));
			Assert.Throws<ArgumentException>(() => Chain.CreateTransactionBuilder()
				.AddHashcoverSpend(coin, wallet.ShrincsPath, shrincs, scriptVerify: Flags | ScriptVerify.CheckShrincs));
			Check(builder => builder.AddHashcoverSpend(coin, wallet.SchnorrPath, schnorr, scriptVerify: Flags), [64, 34, 65]);
			Check(builder => builder.AddHashcoverSpend(coin, wallet.P521Path, p521, scriptVerify: Flags), [132, 68, 65]);
			Check(builder => builder.AddHashcoverSpend(coin, wallet.ShrincsPath, shrincs, scriptVerify: Flags), [5777, 50, 65]);
			Check(builder => wallet.AddCombinedSpend(builder, coin, allSchnorr, allP521, allShrincs), [5777, 132, 64, 152, 65]);
			Assert.Throws<ArgumentException>(() => wallet.AddCombinedSpend(Chain.CreateTransactionBuilder(), coin, schnorr, p521, shrincs));

			void Check(Func<TransactionBuilder, TransactionBuilder> addSpend, int[] witnessSizes)
			{
				var tx = addSpend(Chain.CreateTransactionBuilder())
					.Send(schnorr.PubKey.WitHash, Money.Satoshis(60_000))
					.SetChange(allSchnorr.PubKey.WitHash)
					.SendEstimatedFees(rate)
					.BuildTransaction(true);
				var parsed = Transaction.Parse(tx.ToHex(), Chain);
				var witness = parsed.Inputs[0].WitScript;
				Assert.Equal(witnessSizes, witness.Pushes.Select(item => item.Length));
				Assert.Null(Validate(parsed, Flags));
				Assert.Null(Validate(parsed, Consensus));
				Assert.Equal(0xc3, witness.GetUnsafePush(witness.PushCount - 1)[0]);
				Assert.True(Policy.HashcoverWitnessPolicy.IsStandard(coin.ScriptPubKey, witness, Flags));
				Assert.True(parsed.GetFee(new[] { coin }) >= rate.GetFee(parsed.GetVirtualSize()));
			}
		}

		[Fact]
		public void MatchesTheFourLeafDescriptor()
		{
			string expression = "mr({{raw(20" + Hex(schnorr.PubKey.TaprootInternalKey.ToBytes()) + "ac,c2),raw(42" +
				Hex(p521.PubKey.ToBytes()) + "ac,c2)},{raw(30" + Hex(shrincs.PubKey.ToBytes()) +
				"ac,c2),raw(20" + Hex(allSchnorr.PubKey.TaprootInternalKey.ToBytes()) +
				"ad42" + Hex(allP521.PubKey.ToBytes()) + "ad30" + Hex(allShrincs.PubKey.ToBytes()) + "ac,c2)}})";
			var tree = HashcoverDescriptor.Parse(expression, Chain, requireChecksum: false).Derive();
			Assert.Equal(tree.GetAddress(Chain).ToString(), wallet.Tree.GetAddress(Chain).ToString());
		}

		[Theory]
		[InlineData(PSBTVersion.PSBTv0)]
		[InlineData(PSBTVersion.PSBTv2)]
		public void CombinedLeafNeedsAllThreeSignersInOrder(PSBTVersion version)
		{
			var path = wallet.CombinedPath;
			var copies = Enumerable.Range(0, 3).Select(_ => Unsigned().CreatePSBT(Chain, version).AddCoins(coin)).ToArray();
			byte[] ec = copies[0].Inputs[0].SignHashcover(path, allSchnorr).ToBytes();
			byte[] nist = copies[1].Inputs[0].SignHashcover(path, allP521).ToBytes();
			byte[] pq = copies[2].Inputs[0].SignHashcover(path, allShrincs).ToBytes();

			var two = copies[0].CombineHashcover(copies[1], Flags);
			Assert.Null(wallet.GetCombinedStack(two.Inputs[0]));
			var combined = two.CombineHashcover(copies[2], Flags);
			Assert.Equal(new[] { pq, nist, ec }, wallet.GetCombinedStack(combined.Inputs[0]));
			foreach (byte[][] wrong in new byte[][][] { [[], nist, ec], [pq, [], ec], [pq, nist, []], [pq, ec, nist], [nist, pq, ec] })
				Assert.Throws<InvalidOperationException>(() => combined.Clone().Inputs[0].FinalizeHashcover(path, wrong, Flags));
			combined.Inputs[0].FinalizeHashcover(path, [pq, nist, ec], Flags);
			Assert.Null(Validate(combined.ExtractHashcoverTransaction(Flags), Consensus));
		}

		[Fact]
		public void P521LeafIsOpenUntilItsRulesAreEnforced()
		{
			var tx = Unsigned();
			tx.Inputs[0].WitScript = wallet.P521Path.CreateWitness([new byte[P521PublicKey.SignatureSize]]);
			Assert.Null(Validate(tx, ScriptVerify.Consensus | ScriptVerify.P2MR | ScriptVerify.CheckShrincs));
			Assert.Equal(ScriptError.DiscourageUpgradableTaprootVersion, Validate(tx, ScriptVerify.Hashcover));
			Assert.Equal(ScriptError.P521Sig, Validate(tx, Flags));
		}

		[Fact]
		public void CombinedLeafRejectsKeysThatCanSpendAlone()
		{
			var single = new AnyOrAllWallet.Keys(schnorr.PubKey.TaprootInternalKey, p521.PubKey, shrincs.PubKey);
			var combined = new AnyOrAllWallet.Keys(allSchnorr.PubKey.TaprootInternalKey, allP521.PubKey, allShrincs.PubKey);
			Assert.Throws<ArgumentException>(() => new AnyOrAllWallet(single, combined with { Schnorr = single.Schnorr }));
			Assert.Throws<ArgumentException>(() => new AnyOrAllWallet(single, combined with { P521 = single.P521 }));
			Assert.Throws<ArgumentException>(() => new AnyOrAllWallet(single, combined with { Shrincs = single.Shrincs }));
		}

		public void Dispose()
		{
			schnorr.Dispose();
			allSchnorr.Dispose();
			p521.Dispose();
			allP521.Dispose();
			shrincs.Dispose();
			allShrincs.Dispose();
		}

		private static string Hex(byte[] data) => Encoders.Hex.EncodeData(data);

		private static byte[] Secret(int size, byte last)
		{
			var secret = new byte[size];
			secret[^1] = last;
			return secret;
		}

		private Transaction Unsigned()
		{
			var tx = Chain.CreateTransaction();
			tx.Inputs.Add(coin.Outpoint);
			tx.Outputs.Add(Money.Satoshis(90_000), schnorr.PubKey.WitHash.ScriptPubKey);
			return tx;
		}

		private ScriptError? Validate(Transaction tx, ScriptVerify flags)
		{
			var validator = tx.CreateValidator(new[] { coin.TxOut });
			validator.ScriptVerify = flags;
			return validator.ValidateInput(0).Error;
		}
	}
}
#endif
