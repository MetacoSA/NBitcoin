using System;
using System.Security.Cryptography;
using System.Threading;
using NBitcoin;
using NBitcoin.Crypto;
using NBitcoin.Examples;

if (args is ["--shrincsnet"])
{
	ShrincsnetDemo.Run();
	return;
}
if (args is ["--hashstone"])
{
	HashstoneDemo.Run();
	return;
}
if (args is ["--any-or-all"])
{
	AnyOrAllDemo.Run();
	return;
}
if (args.Length != 0)
{
	Console.Error.WriteLine("Usage: ShrincsWallet [--shrincsnet|--hashstone|--any-or-all]");
	Environment.ExitCode = 2;
	return;
}


Console.WriteLine("Offline Hashcover draft demo. Do not fund these outputs.");
byte[] seed = RandomNumberGenerator.GetBytes(ShrincsPrivateKey.SeedSize);
try
{
	using var receiveKey = ShrincsPrivateKey.FromSeed(seed, depth: 1);
	using var recipientKey = new Key();
	Script receiveScript = ShrincsWallet.GetReceiveScript(receiveKey.PubKey);
	var payment = new TxOut(Money.Satoshis(60_000), recipientKey.PubKey.WitHash.ScriptPubKey);
	var feeRate = new FeeRate(2m);
	Console.WriteLine($"Watch-only receive address: {ShrincsWallet.GetReceiveAddress(receiveKey.PubKey)}");

	SpendSyntheticCoin(receiveKey, new DemoReservation(receiveKey.PubKey), "Stateful", maxSignatureSize: 548);
	using var restoredKey = ShrincsPrivateKey.FromSeed(seed, depth: 1);
	SpendSyntheticCoin(restoredKey, null, "Restored (stateless)");

	void SpendSyntheticCoin(ShrincsPrivateKey key, IShrincsState? state, string mode,
		int maxSignatureSize = ShrincsPublicKey.StatelessSignatureSize)
	{
		using var changeKey = ShrincsPrivateKey.Generate(depth: 1);
		Script changeScript = ShrincsWallet.GetReceiveScript(changeKey.PubKey);
		var coin = new Coin(new OutPoint(new uint256(RandomNumberGenerator.GetBytes(32)), 0),
			new TxOut(Money.Satoshis(100_000), receiveScript));
		var unsigned = ShrincsWallet.CreateSpend(coin, payment, changeScript, feeRate, maxSignatureSize);
		var approvedFee = unsigned.GetFee(new[] { coin });
		if (unsigned.Outputs.Count != 2 || unsigned.Outputs[0].ScriptPubKey != payment.ScriptPubKey ||
			unsigned.Outputs[0].Value != payment.Value || unsigned.Outputs[1].ScriptPubKey != changeScript ||
			approvedFee <= Money.Zero || approvedFee > Money.Satoshis(4_000))
			throw new InvalidOperationException("The unsigned payment, change, or fee did not pass wallet approval.");
		var signed = ShrincsWallet.SignSpend(unsigned, coin, key, state);
		var decoded = Transaction.Parse(signed.ToHex(), Network.RegTest);
		if (!ShrincsWallet.VerifySpend(decoded, coin))
			throw new InvalidOperationException("The draft witness failed local verification.");

		long fee = decoded.GetFee(new[] { coin }).Satoshi;
		int vsize = decoded.GetVirtualSize();
		int signatureSize = decoded.Inputs[0].WitScript.GetUnsafePush(0).Length;
		if (fee != approvedFee.Satoshi || (decimal)fee / vsize < feeRate.SatoshiPerByte)
			throw new InvalidOperationException("Discard the signed candidate and keep its leaf reservation spent.");
		Console.WriteLine($"{mode} payment: {payment.Value.Satoshi:N0} sat, change: {decoded.Outputs[1].Value.Satoshi:N0} sat.");
		Console.WriteLine($"{mode}: {signatureSize:N0} B signature, {vsize:N0} vB, {fee:N0} sat fee ({(decimal)fee / vsize:F2} sat/vB).");
	}
}
finally
{
	CryptographicOperations.ZeroMemory(seed);
}

// This allocator is only for a fresh, disposable example key. It is not durable.
sealed class DemoReservation(ShrincsPublicKey publicKey) : IShrincsState
{
	private int used;

	public int? ReserveLeaf(ShrincsPublicKey key, int leafCount) =>
		key.Equals(publicKey) && Interlocked.Exchange(ref used, 1) == 0 ? 0 : null;
}
