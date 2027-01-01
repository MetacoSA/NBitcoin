using System;
using System.Linq;
using NBitcoin;
using NBitcoin.Crypto;
using NBitcoin.Examples;

internal static class HashstoneDemo
{
	public static void Run()
	{
		Console.WriteLine("Offline Hashstone draft demo with synthetic coins. Do not fund these outputs.");
		var schnorrMaster = ExtKey.CreateFromSeed(Enumerable.Range(1, 32).Select(i => (byte)i).ToArray());
		var p521Master = P521ExtKey.CreateFromSeed(Enumerable.Range(33, 32).Select(i => (byte)i).ToArray());
		using var receiveKey = schnorrMaster.PrivateKey;
		using var p521Account = p521Master.Derive(1851u | 0x80000000u).Derive(4u | 0x80000000u);
		using var p521Receive = p521Account.Derive(0);
		using var p521Private = p521Receive.ToPrivateKey();
		using var shrincs = ShrincsPrivateKey.FromSeed(Enumerable.Repeat((byte)0x42, 48).ToArray(), depth: 1);
		using var changeShrincs = ShrincsPrivateKey.Generate(depth: 1);
		using var p521Change = p521Account.Derive(1);
		using var recipient = new Key();
		var wallet = new HashstoneWallet(schnorrMaster.Neuter(), p521Private.PubKey, shrincs.PubKey, Bitcoin.Instance.Shrincsnet);
		var change = new HashstoneWallet(schnorrMaster.Neuter().Derive(1),
			p521Change.PubKey, changeShrincs.PubKey, Bitcoin.Instance.Shrincsnet);
		var payment = new TxOut(Money.Satoshis(60_000), recipient.PubKey.WitHash.ScriptPubKey);
		var coin = new Coin(new OutPoint(new uint256(Enumerable.Repeat((byte)0x11, 32).ToArray()), 0),
			new TxOut(Money.Satoshis(100_000), wallet.ScriptPubKey));
		var rate = new FeeRate(2m);
		Console.WriteLine($"Receive: {wallet.Address}");
		Console.WriteLine($"Change:  {change.Address}");
		Show("Schnorr", wallet.Spend(coin, payment, change.ScriptPubKey, rate, receiveKey));
		Show("P-521 + SHRINCS", wallet.Spend(coin, payment, change.ScriptPubKey, rate, p521Private, shrincs));

		void Show(string path, Transaction signed)
		{
			var decoded = Transaction.Parse(signed.ToHex(), Bitcoin.Instance.Shrincsnet);
			if (!wallet.VerifySpend(decoded, coin))
				throw new InvalidOperationException("The Hashstone witness failed local verification.");
			Console.WriteLine($"{path}: {decoded.GetVirtualSize():N0} vB, " +
				$"{decoded.GetFee(new[] { coin }).Satoshi:N0} sat fee.");
		}
	}
}
