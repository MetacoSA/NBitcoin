using System;
using System.Security.Cryptography;
using NBitcoin;
using NBitcoin.Crypto;
using NBitcoin.Examples;

internal static class ShrincsnetDemo
{
	public static void Run()
	{
		Console.WriteLine("Offline SHRINCSnet Hashcover demo with synthetic coins. Do not fund these outputs.");
		var master = ExtKey.CreateFromSeed(RandomNumberGenerator.GetBytes(32));
		using var masterKey = master.PrivateKey;
		var receive = master.Derive(new KeyPath("0/0"));
		var change = master.Derive(new KeyPath("1/0"));
		using var receiveKey = receive.PrivateKey;
		using var changeKey = change.PrivateKey;
		using var receivePq = ShrincsPrivateKey.Generate(depth: 1);
		using var changePq = ShrincsPrivateKey.Generate(depth: 1);
		using var recipient = new Key();
		var wallet = new ShrincsnetWallet(receive.Neuter(), receivePq.PubKey);
		var changeWallet = new ShrincsnetWallet(change.Neuter(), changePq.PubKey);
		var payment = new TxOut(Money.Satoshis(60_000), recipient.PubKey.WitHash.ScriptPubKey);
		var coin = new Coin(new OutPoint(new uint256(RandomNumberGenerator.GetBytes(32)), 0),
			new TxOut(Money.Satoshis(100_000), wallet.ScriptPubKey));
		var rate = new FeeRate(2m);
		Console.WriteLine($"Receive: {wallet.Address}");
		Console.WriteLine($"Change:  {changeWallet.Address}");
		Console.WriteLine($"Required network checkpoint: block {ShrincsnetSettings.HashcoverActivationHeight} ({ShrincsnetSettings.ActivationBlockHash}).");
		Show("Schnorr", wallet.Spend(coin, payment, changeWallet.ScriptPubKey, rate, receiveKey));
		Show("Stateless SHRINCS", wallet.Spend(coin, payment, changeWallet.ScriptPubKey, rate, receivePq));

		void Show(string path, Transaction signed)
		{
			var decoded = Transaction.Parse(signed.ToHex(), Bitcoin.Instance.Shrincsnet);
			if (!wallet.VerifySpend(decoded, coin))
				throw new InvalidOperationException("The draft witness failed local verification.");
			Console.WriteLine($"{path}: {decoded.Inputs[0].WitScript.GetUnsafePush(0).Length:N0} B signature, " +
				$"{decoded.GetVirtualSize():N0} vB, {decoded.GetFee(new[] { coin }).Satoshi:N0} sat fee.");
		}
	}
}
