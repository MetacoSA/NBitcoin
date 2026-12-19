#if HAS_SPAN
using System;
using System.Linq;
using NBitcoin.Crypto;
using NBitcoin.Examples;
using Xunit;

namespace NBitcoin.Tests
{
	[Trait("UnitTest", "UnitTest")]
	public class HashstoneWalletTests
	{
		[Fact]
		public void SignsAndVerifiesBothP2MRRoutes()
		{
			var master = ExtKey.CreateFromSeed(new byte[32]);
			using var schnorr = master.PrivateKey;
			using var p521 = P521PrivateKey.FromBytes(Enumerable.Repeat((byte)0x01, 66).ToArray());
			using var shrincs = ShrincsPrivateKey.FromSeed(new byte[48], depth: 1);
			using var recipient = new Key();
			var policy = new HashstoneWallet(master.Neuter(), p521.PubKey, shrincs.PubKey, Network.RegTest);
			var coin = new Coin(new OutPoint(uint256.One, 0), new TxOut(Money.Satoshis(100_000), policy.ScriptPubKey));
			var pay = new TxOut(Money.Satoshis(60_000), recipient.PubKey.WitHash.ScriptPubKey);
			var change = new HashstoneWallet(master.Neuter().Derive(1), p521.PubKey, shrincs.PubKey, Network.RegTest).ScriptPubKey;
			var rate = new FeeRate(2m);

			Assert.Throws<ArgumentException>(() => policy.Spend(coin, pay, change, rate, recipient));
			Assert.Throws<ArgumentException>(() => policy.Spend(coin, pay, change, rate, P521PrivateKey.Generate(), shrincs));
			var schnorrTx = policy.Spend(coin, pay, change, rate, schnorr);
			var hybridTx = policy.Spend(coin, pay, change, rate, p521, shrincs);
			Check(schnorrTx, [64, 34, 33]);
			Check(hybridTx, [5777, 132, 118, 33]);

			void Check(Transaction tx, int[] witnessSizes)
			{
				var parsed = Transaction.Parse(tx.ToHex(), Network.RegTest);
				Assert.True(policy.VerifySpend(parsed, coin));
				Assert.Equal(witnessSizes, Enumerable.Range(0, parsed.Inputs[0].WitScript.PushCount)
					.Select(i => parsed.Inputs[0].WitScript.GetUnsafePush(i).Length));
				Assert.Equal(0xc1, parsed.Inputs[0].WitScript.GetUnsafePush(witnessSizes.Length - 1)[0]);
				Assert.True(parsed.GetFee(new[] { coin }) >= rate.GetFee(parsed.GetVirtualSize()));
				var changed = parsed.Clone();
				changed.Outputs[0].Value += Money.Satoshis(1);
				Assert.False(policy.VerifySpend(changed, coin));
				var altered = parsed.Clone();
				altered.Inputs[0].WitScript.GetUnsafePush(witnessSizes.Length - 1)[^1] ^= 1;
				Assert.False(policy.VerifySpend(altered, coin));
			}
		}
	}
}
#endif
