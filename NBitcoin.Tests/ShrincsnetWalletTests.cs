#if HAS_SPAN
using System;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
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
		public async Task RegistersTheCustomSignetOnceWithoutChangingDefaultSignet()
		{
			var bitcoin = Bitcoin.Instance;
			var signet = bitcoin.Signet;
			var attempts = Enumerable.Range(0, 16).Select(_ => Task.Run(() => bitcoin.Shrincsnet));
			var networks = await Task.WhenAll(attempts);
			var network = networks[0];
			Assert.All(networks, item => Assert.Same(network, item));
			Assert.Same(network, Network.GetNetwork("shrincsnet"));
			Assert.Same(network, bitcoin.GetNetwork(new ChainName("shrincsnet")));
			Assert.Same(signet, bitcoin.Signet);
			Assert.Same(signet, Network.GetNetwork("signet"));
			Assert.NotEqual(signet.Magic, network.Magic);
			Assert.Equal(TimeSpan.FromSeconds(600), signet.Consensus.PowTargetSpacing);
			Assert.Equal(TimeSpan.FromSeconds(150), network.Consensus.PowTargetSpacing);
			Assert.Equal(8064, network.Consensus.DifficultyAdjustmentInterval);
			Assert.Equal(38333, network.DefaultPort);
			Assert.Equal(38332, network.RPCPort);
			Assert.Equal("shrincsnet.com", Assert.Single(network.DNSSeeds).Host);
			Assert.Empty(network.SeedNodes);
			Assert.Equal(ShrincsnetSettings.GenesisHash, network.GetGenesis().GetHash().ToString());
			Assert.Equal(signet.GetGenesis().GetHash(), network.GetGenesis().GetHash());
			byte[] challenge = Encoders.Hex.DecodeData(ShrincsnetSettings.Challenge);
			byte[] digest = SHA256.HashData(SHA256.HashData([(byte)challenge.Length, .. challenge]));
			Assert.Equal(digest[..4], network.MagicBytes);
			Assert.Equal(new byte[] { 0x79, 0x2c, 0xf6, 0x96 }, network.MagicBytes);
			Assert.Equal(1, ShrincsnetSettings.HashstoneActivationHeight);
			Assert.Equal("000001b79fd622b52cdda534e19b38d95414b0aa1ed7fa408e02c6ea7606c6bb", ShrincsnetSettings.ActivationBlockHash);
			Assert.Throws<ArgumentException>(() => bitcoin.InitCustomSignet(SignetSettings.Default with { Name = "SHRINCSnet" }));
		}

		[Fact]
		public void MatchesIndependentlyVerifiedTaggedRoot()
		{
			var normal = new PubKey("02b7d58a495103eefb9bab132b928dc219489942b324b8dd2182820ba750ea3b1c");
			var chainCode = Encoders.Hex.DecodeData("f794f69236344ec30b340aa8c9331610c05485f345dbef9263001c225babc75a");
			var pq = new ShrincsPublicKey(Encoders.Hex.DecodeData(
				"053e471bdc1ae18063cfe61c75931f280c7bf9c4a7fff0330aa0ce684912d6a2a597bd884523cc1bc10626e6c4186840"));
			var policy = new ShrincsnetWallet(new ExtPubKey(normal, chainCode), pq);
			Assert.Equal("5220f05540049935d9e279b01acf2e41d3360795b6ef246b60cd6b1550586243c56f",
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
				var parsed = Transaction.Parse(tx.ToHex(), Bitcoin.Instance.Shrincsnet);
				Assert.True(policy.VerifySpend(parsed, coin));
				var witness = parsed.Inputs[0].WitScript;
				Assert.Equal(witnessSizes, Enumerable.Range(0, witness.PushCount).Select(i => witness.GetUnsafePush(i).Length));
				Assert.Equal(0xc3, witness.GetUnsafePush(2)[0]);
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
