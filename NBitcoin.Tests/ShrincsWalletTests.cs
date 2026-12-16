#if HAS_SPAN
#nullable enable
using System;
using System.IO;
using System.Linq;
using NBitcoin.Crypto;
using NBitcoin.DataEncoders;
using NBitcoin.Examples;
using Newtonsoft.Json.Linq;
using Xunit;

namespace NBitcoin.Tests
{
	[Trait("UnitTest", "UnitTest")]
	public class ShrincsWalletTests
	{
		[Fact]
		public void ReceivesAndSignsBothWaysWithTheFallbackFee()
		{
			using var key = Key(1);
			using var recipient = Key(2);
			using var change = Key(3);
			var coin = Fund(key);
			var root = Encoders.Bech32("bcrt").Decode(ShrincsWallet.GetReceiveAddress(key.PubKey), out byte version);
			Assert.Equal(2, version);
			Assert.Equal(coin.ScriptPubKey.ToBytes()[2..], root);

			var payment = Pay(recipient);
			var changeScript = ShrincsWallet.GetReceiveScript(change.PubKey);
			var feeRate = new FeeRate(2.5m);
			var unsigned = ShrincsWallet.CreateSpend(coin, payment, changeScript, feeRate);
			var counter = new TestCounter(key.PubKey);
			var stateful = ShrincsWallet.SignSpend(unsigned, coin, key, counter);
			var stateless = ShrincsWallet.SignSpend(unsigned, coin, key);

			Assert.Equal(0, unsigned.Inputs[0].WitScript.PushCount);
			Assert.Equal(1, counter.Next);
			Assert.Equal(548, stateful.Inputs[0].WitScript.GetUnsafePush(0).Length);
			Assert.Equal(ShrincsPublicKey.StatelessSignatureSize, stateless.Inputs[0].WitScript.GetUnsafePush(0).Length);
			Assert.Equal(payment.ToBytes(), stateless.Outputs[0].ToBytes());
			Assert.Equal(changeScript, stateless.Outputs[1].ScriptPubKey);
			Assert.False(stateless.Outputs[1].IsDust());

			var fee = Money.Satoshis(Math.Ceiling(feeRate.SatoshiPerByte * stateless.GetVirtualSize()));
			Assert.Equal(fee, coin.Amount - stateless.TotalOut);
			Assert.Equal(fee, coin.Amount - stateful.TotalOut);
			Assert.True(stateful.GetVirtualSize() < stateless.GetVirtualSize());

			foreach (var signed in new[] { stateful, stateless })
			{
				var parsed = Transaction.Parse(signed.ToHex(), Network.RegTest);
				Assert.Equal(unsigned.GetHash(), parsed.GetHash());
				Assert.Equal(signed.ToHex(), parsed.ToHex());
				Assert.True(ShrincsWallet.VerifySpend(parsed, coin));
			}
		}

		[Fact]
		public void CanBudgetForAKnownStatefulSignatureSize()
		{
			using var key = Key(10);
			using var recipient = Key(11);
			using var change = Key(12);
			var coin = Fund(key);
			var payment = Pay(recipient);
			var changeScript = ShrincsWallet.GetReceiveScript(change.PubKey);
			var feeRate = new FeeRate(2.5m);
			var unsigned = ShrincsWallet.CreateSpend(coin, payment, changeScript, feeRate, maxSignatureSize: 548);
			var stateful = ShrincsWallet.SignSpend(unsigned, coin, key, new TestCounter(key.PubKey));
			var stateless = ShrincsWallet.SignSpend(unsigned, coin, key);

			Assert.Equal(548, stateful.Inputs[0].WitScript.GetUnsafePush(0).Length);
			Assert.True(ShrincsWallet.VerifySpend(stateful, coin));
			Assert.True(ShrincsWallet.VerifySpend(stateless, coin));
			var fee = coin.Amount - stateful.TotalOut;
			Assert.Equal(Money.Satoshis(Math.Ceiling(feeRate.SatoshiPerByte * stateful.GetVirtualSize())), fee);
			Assert.True(fee < Money.Satoshis(Math.Ceiling(feeRate.SatoshiPerByte * stateless.GetVirtualSize())));
			Assert.Throws<ArgumentOutOfRangeException>(() => ShrincsWallet.CreateSpend(coin, payment, changeScript, feeRate, 547));
			Assert.Throws<ArgumentOutOfRangeException>(() => ShrincsWallet.CreateSpend(coin, payment, changeScript, feeRate,
				ShrincsPublicKey.StatelessSignatureSize + 1));
		}

		[Fact]
		public void RestoresKeysAndFallsBackWhenCounterIsUnavailableOrExhausted()
		{
			using var original = Key(4);
			using var recipient = Key(5);
			using var change = Key(6);
			var coin = Fund(original);
			var unsigned = ShrincsWallet.CreateSpend(coin, Pay(recipient),
				ShrincsWallet.GetReceiveScript(change.PubKey), new FeeRate(1m));
			var counter = new TestCounter(original.PubKey);
			var first = ShrincsWallet.SignSpend(unsigned, coin, original, counter);
			using var restored = ShrincsPrivateKey.Import(original.ToBytes());
			Assert.Equal(ShrincsWallet.GetReceiveAddress(original.PubKey), ShrincsWallet.GetReceiveAddress(restored.PubKey));
			var second = ShrincsWallet.SignSpend(unsigned, coin, restored, counter);
			Assert.Equal(2, counter.Next);
			Assert.False(first.Inputs[0].WitScript.GetUnsafePush(0).SequenceEqual(second.Inputs[0].WitScript.GetUnsafePush(0)));
			Assert.True(ShrincsWallet.VerifySpend(first, coin));
			Assert.True(ShrincsWallet.VerifySpend(second, coin));

			var fallback = ShrincsWallet.SignSpend(unsigned, coin, restored, counter);
			var unavailable = ShrincsWallet.SignSpend(unsigned, coin, restored);
			Assert.Equal(2, counter.Next);
			Assert.Equal(ShrincsPublicKey.StatelessSignatureSize, fallback.Inputs[0].WitScript.GetUnsafePush(0).Length);
			Assert.True(ShrincsWallet.VerifySpend(fallback, coin));
			Assert.True(ShrincsWallet.VerifySpend(unavailable, coin));
		}

		[Fact]
		public void RejectsChangedOutputsPrevoutMetadataAndWitness()
		{
			using var key = Key(7);
			using var recipient = Key(8);
			using var change = Key(9);
			var coin = Fund(key);
			var unsigned = ShrincsWallet.CreateSpend(coin, Pay(recipient),
				ShrincsWallet.GetReceiveScript(change.PubKey), new FeeRate(1m));
			var counter = new TestCounter(key.PubKey);
			Assert.Throws<ArgumentException>(() => ShrincsWallet.SignSpend(unsigned, coin, recipient, counter));
			Assert.Equal(0, counter.Next);
			var signed = ShrincsWallet.SignSpend(unsigned, coin, key, counter);
			Assert.True(ShrincsWallet.VerifySpend(signed, coin));

			var mutated = signed.Clone();
			mutated.Outputs[0].Value += Money.Satoshis(1);
			Assert.False(ShrincsWallet.VerifySpend(mutated, coin));
			var wrongAmount = new Coin(coin.Outpoint, new TxOut(coin.Amount + Money.Satoshis(1), coin.ScriptPubKey));
			Assert.False(ShrincsWallet.VerifySpend(signed, wrongAmount));
			var wrongOutpoint = new Coin(new OutPoint(coin.Outpoint.Hash, 1), coin.TxOut);
			Assert.False(ShrincsWallet.VerifySpend(signed, wrongOutpoint));

			for (int push = 0; push < 3; push++)
			{
				mutated = signed.Clone();
				mutated.Inputs[0].WitScript.GetUnsafePush(push)[^1] ^= 1;
				Assert.False(ShrincsWallet.VerifySpend(mutated, coin));
			}
			Assert.True(ShrincsWallet.VerifySpend(signed, coin));
			Assert.Throws<ArgumentException>(() => ShrincsWallet.CreateSpend(coin, Pay(recipient), coin.ScriptPubKey, new FeeRate(1m)));
			Assert.Throws<ArgumentException>(() => ShrincsWallet.CreateSpend(coin, Pay(recipient),
				ShrincsWallet.GetReceiveScript(change.PubKey), new FeeRate(100m)));
		}

		[Theory]
		[InlineData("p2mr/shrincs: SHRINCS key, stateful signature", true)]
		[InlineData("p2mr/shrincs: SHRINCS key, stateless signature (5777 bytes)", true)]
		[InlineData("p2mr/shrincs: SHRINCS key, invalid signature", false)]
		public void ChecksPinnedHashcoverWitness(string description, bool expected)
		{
			var path = Path.Combine(AppContext.BaseDirectory, "data", "shrincs-wallet", "hashcover-p2mr.json");
			var vectors = JArray.Parse(File.ReadAllText(path));
			var vector = vectors.Single(v => (string?)v["comment"] == description);
			var transaction = Transaction.Parse((string)vector["tx"]!, Network.RegTest);
			int index = (int)vector["index"]!;
			var prevout = new TxOut();
			prevout.ReadWrite(new BitcoinStream(Encoders.Hex.DecodeData((string)vector["prevouts"]![index]!)));
			var coin = new Coin(transaction.Inputs[index].PrevOut, prevout);
			var witness = ReadWitness(vector[expected ? "success" : "failure"]!);
			transaction.Inputs[index].WitScript = new WitScript(witness);
			Assert.Equal(expected, ShrincsWallet.VerifySpend(transaction, coin));
			if (!expected)
			{
				var valid = vectors.Single(v => (string?)v["comment"] == "p2mr/shrincs: SHRINCS key, stateful signature");
				var validWitness = ReadWitness(valid["success"]!);
				Assert.Equal(TransactionCheckResult.Success, transaction.Check());
				Assert.Equal((string?)valid["prevouts"]![index], (string?)vector["prevouts"]![index]);
				Assert.Equal(validWitness[0].Length, witness[0].Length);
				Assert.Equal(validWitness[1], witness[1]);
				Assert.Equal(validWitness[2], witness[2]);
			}
		}

		private static byte[][] ReadWitness(JToken result) =>
			result["witness"]!.Select(push => Encoders.Hex.DecodeData((string)push!)).ToArray();

		private static ShrincsPrivateKey Key(byte id)
		{
			var seed = new byte[48];
			seed[0] = id;
			return ShrincsPrivateKey.FromSeed(seed, depth: 1);
		}

		private static Coin Fund(ShrincsPrivateKey key) =>
			new(new OutPoint(uint256.One, 0), new TxOut(Money.Satoshis(100_000), ShrincsWallet.GetReceiveScript(key.PubKey)));

		private static TxOut Pay(ShrincsPrivateKey key) =>
			new(Money.Satoshis(50_000), ShrincsWallet.GetReceiveScript(key.PubKey));

		private sealed class TestCounter(ShrincsPublicKey key) : IShrincsState
		{
			public int Next { get; private set; }

			public int? ReserveLeaf(ShrincsPublicKey publicKey, int leafCount)
			{
				Assert.Equal(key, publicKey);
				return Next < leafCount ? Next++ : null;
			}
		}
	}
}
#endif
