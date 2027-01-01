using System;
using System.Linq;
using NBitcoin;
using NBitcoin.Crypto;
using NBitcoin.Examples;

internal static class AnyOrAllDemo
{
	private sealed record KeySet(Key Schnorr, P521PrivateKey P521, ShrincsPrivateKey Shrincs) : IDisposable
	{
		public static KeySet Generate() => new(new Key(), P521PrivateKey.Generate(), ShrincsPrivateKey.Generate(depth: 1));

		public AnyOrAllWallet.Keys Public => new(Schnorr.PubKey.TaprootInternalKey, P521.PubKey, Shrincs.PubKey);

		public void Dispose()
		{
			Schnorr.Dispose();
			P521.Dispose();
			Shrincs.Dispose();
		}
	}

	public static void Run()
	{
		Console.WriteLine("Offline four-leaf Hashstone demo with synthetic coins. Do not fund these outputs.");
		using var single = KeySet.Generate();
		using var combined = KeySet.Generate();
		using var nextSingle = KeySet.Generate();
		using var nextCombined = KeySet.Generate();
		using var recipient = new Key();
		var wallet = new AnyOrAllWallet(single.Public, combined.Public);
		var change = new AnyOrAllWallet(nextSingle.Public, nextCombined.Public);
		var coin = new Coin(new OutPoint(new uint256(Enumerable.Repeat((byte)0x11, 32).ToArray()), 0),
			new TxOut(Money.Satoshis(100_000), wallet.Tree.ScriptPubKey));
		Console.WriteLine($"Receive: {wallet.Tree.GetAddress(Bitcoin.Instance.Shrincsnet)}");
		Console.WriteLine($"Change:  {change.Tree.GetAddress(Bitcoin.Instance.Shrincsnet)}");
		Show("Schnorr only", builder => builder.AddHashcoverSpend(coin, wallet.SchnorrPath, single.Schnorr, scriptVerify: ScriptVerify.ShrincsnetHashstone));
		Show("P-521 only", builder => builder.AddHashcoverSpend(coin, wallet.P521Path, single.P521, scriptVerify: ScriptVerify.ShrincsnetHashstone));
		Show("SHRINCS only", builder => builder.AddHashcoverSpend(coin, wallet.ShrincsPath, single.Shrincs, scriptVerify: ScriptVerify.ShrincsnetHashstone));
		Show("All three", builder => wallet.AddCombinedSpend(builder, coin, combined.Schnorr, combined.P521, combined.Shrincs));

		void Show(string path, Func<TransactionBuilder, TransactionBuilder> addSpend)
		{
			var signed = addSpend(Bitcoin.Instance.Shrincsnet.CreateTransactionBuilder())
				.Send(recipient.PubKey.WitHash, Money.Satoshis(60_000))
				.SetChange(change.Tree.ScriptPubKey)
				.SendEstimatedFees(new FeeRate(2m))
				.BuildTransaction(sign: true);
			var validator = Transaction.Parse(signed.ToHex(), Bitcoin.Instance.Shrincsnet).CreateValidator(new[] { coin.TxOut });
			validator.ScriptVerify = ScriptVerify.ShrincsnetHashstone;
			if (validator.ValidateInput(0).Error is { } error)
				throw new InvalidOperationException($"The {path} witness failed local verification ({error}).");
			Console.WriteLine($"{path}: {signed.GetVirtualSize():N0} vB, {signed.GetFee(new[] { coin }).Satoshi:N0} sat fee.");
		}
	}
}
