#if HAS_SPAN
using System.Linq;
using NBitcoin.Crypto;
using NBitcoin.DataEncoders;
using NBitcoin.Examples;
using Xunit;

namespace NBitcoin.Tests
{
	[Trait("UnitTest", "UnitTest")]
	public class ShrincsnetWalletTests
	{
		[Fact]
		public void MatchesIndependentlyVerifiedTaggedRoot()
		{
			var normal = new PubKey("02b7d58a495103eefb9bab132b928dc219489942b324b8dd2182820ba750ea3b1c");
			var chainCode = Encoders.Hex.DecodeData("f794f69236344ec30b340aa8c9331610c05485f345dbef9263001c225babc75a");
			var pq = new ShrincsPublicKey(Encoders.Hex.DecodeData(
				"053e471bdc1ae18063cfe61c75931f280c7bf9c4a7fff0330aa0ce684912d6a2a597bd884523cc1bc10626e6c4186840"));
			var policy = new ShrincsnetWallet(new ExtPubKey(normal, chainCode), pq);
			Assert.Equal("522054428209a0af26fa97bdfe5ba10dc311d4122bad00eecb5e093355a744c1eab3",
				policy.ScriptPubKey.ToHex());
			Assert.StartsWith("tb1z", policy.Address);
			Assert.Equal(policy.ScriptPubKey.ToBytes()[2..], Encoders.Bech32("tb").Decode(policy.Address, out byte version));
			Assert.Equal(2, version);
		}

		[Fact]
		public void SignsAndVerifiesBothRoutesWithDepthOneControlBlocks()
		{
			var master = ExtKey.CreateFromSeed(new byte[32]);
			using var schnorr = master.PrivateKey;
			using var shrincs = ShrincsPrivateKey.FromSeed(new byte[48], depth: 1);
			using var recipient = new Key();
			var policy = new ShrincsnetWallet(master.Neuter(), shrincs.PubKey);
			var coin = new Coin(new OutPoint(uint256.One, 0), new TxOut(Money.Satoshis(100_000), policy.ScriptPubKey));
			var pay = new TxOut(Money.Satoshis(60_000), recipient.PubKey.WitHash.ScriptPubKey);
			var change = new ShrincsnetWallet(master.Neuter().Derive(1), shrincs.PubKey).ScriptPubKey;
			var rate = new FeeRate(2m);
			Assert.Throws<System.ArgumentException>(() => policy.Spend(coin, pay, change, rate, recipient));
			var normalTx = policy.Spend(coin, pay, change, rate, schnorr);
			var pqTx = policy.Spend(coin, pay, change, rate, shrincs);
			Check(normalTx, [64, 34, 33], 160);
			Check(pqTx, [5777, 84, 33], 1601);

			void Check(Transaction tx, int[] witnessSizes, int vsize)
			{
				var parsed = Transaction.Parse(tx.ToHex(), Network.TestNet);
				Assert.True(policy.VerifySpend(parsed, coin));
				var witness = parsed.Inputs[0].WitScript;
				Assert.Equal(witnessSizes, Enumerable.Range(0, witness.PushCount).Select(i => witness.GetUnsafePush(i).Length));
				Assert.Equal(0xc1, witness.GetUnsafePush(2)[0]);
				Assert.Equal(vsize, parsed.GetVirtualSize());
				Assert.Equal(Money.Satoshis(vsize * 2), parsed.GetFee(new[] { coin }));
				var changedPrevout = new Coin(coin.Outpoint, new TxOut(coin.Amount + Money.Satoshis(1), coin.ScriptPubKey));
				Assert.False(policy.VerifySpend(parsed, changedPrevout));
				var changedProof = parsed.Clone();
				changedProof.Inputs[0].WitScript.GetUnsafePush(2)[^1] ^= 1;
				Assert.False(policy.VerifySpend(changedProof, coin));
				var changedPayment = parsed.Clone();
				changedPayment.Outputs[0].Value += Money.Satoshis(1);
				Assert.False(policy.VerifySpend(changedPayment, coin));
			}
		}
	}
}
#endif
