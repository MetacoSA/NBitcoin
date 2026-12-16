#nullable enable
using System;
using NBitcoin.Crypto;

namespace NBitcoin.Examples
{
	public static class ShrincsWallet
	{
		public static Script GetReceiveScript(ShrincsPublicKey publicKey) =>
			P2MRSpendInfo.FromLeaf(CreateLeaf(publicKey)).ScriptPubKey;

		public static string GetReceiveAddress(ShrincsPublicKey publicKey) =>
			P2MRSpendInfo.FromLeaf(CreateLeaf(publicKey)).GetAddress(Network.RegTest).ToString();

		public static Transaction CreateSpend(Coin coin, TxOut payment, Script changeScript, FeeRate feeRate,
			int maxSignatureSize = ShrincsPublicKey.StatelessSignatureSize)
		{
			if (maxSignatureSize < 548 || maxSignatureSize > ShrincsPublicKey.StatelessSignatureSize)
				throw new ArgumentOutOfRangeException(nameof(maxSignatureSize));
			var leaf = CreateLeaf(new ShrincsPublicKey(new byte[ShrincsPublicKey.Size]));
			var control = P2MRSpendInfo.FromLeaf(leaf).GetControlBlock(leaf);
			return CreateSpend(Network.RegTest, coin, payment, changeScript, feeRate,
				control.CreateWitness(leaf, [new byte[maxSignatureSize]]));
		}

		internal static Transaction CreateSpend(Network serializationNetwork, Coin coin, TxOut payment,
			Script changeScript, FeeRate feeRate, WitScript estimatedWitness)
		{
			if (payment.Value <= Money.Zero || payment.Value >= coin.Amount ||
				payment.ScriptPubKey.Length == 0 || payment.IsDust() ||
				changeScript.Length == 0 || changeScript == coin.ScriptPubKey ||
				changeScript == payment.ScriptPubKey)
				throw new ArgumentException("Expected a payable recipient and a distinct change script.");

			var transaction = serializationNetwork.CreateTransaction();
			transaction.Version = 2;
			transaction.Inputs.Add(coin.Outpoint);
			transaction.Outputs.Add(payment.Clone());
			var change = transaction.Outputs.Add(coin.Amount - payment.Value, changeScript);
			transaction.Inputs[0].WitScript = estimatedWitness;
			change.Value -= Money.Satoshis(Math.Ceiling(feeRate.SatoshiPerByte * transaction.GetVirtualSize()));
			transaction.Inputs[0].WitScript = WitScript.Empty;
			if (change.Value <= Money.Zero || change.IsDust() || !SpendsCoin(transaction, coin))
				throw new ArgumentException("Insufficient funds for the payment, change, and fee.");
			return transaction;
		}

		public static Transaction SignSpend(Transaction transaction, Coin coin, ShrincsPrivateKey signer,
			IShrincsState? state = null)
		{
			var signed = transaction.Clone();
			var leaf = CreateLeaf(signer.PubKey);
			var output = P2MRSpendInfo.FromLeaf(leaf);
			if (!SpendsCoin(signed, coin) || signed.Inputs[0].WitScript.PushCount != 0 ||
				coin.ScriptPubKey != output.ScriptPubKey)
				throw new ArgumentException("Expected an unsigned spend of this signer's single-leaf output.");

			var prevouts = signed.PrecomputeTransactionData(new TxOut[] { coin.TxOut });
			var signature = ShrincsTransactionSignature.Sign(signer, signed, prevouts, new TaprootExecutionData(0, leaf.LeafHash), state);
			signed.Inputs[0].WitScript = output.GetControlBlock(leaf).CreateWitness(leaf, [signature.ToBytes()]);
			return signed;
		}

		public static bool VerifySpend(Transaction transaction, Coin coin)
		{
			if (!SpendsCoin(transaction, coin))
				return false;
			var witness = transaction.Inputs[0].WitScript;
			if (witness.PushCount != 3)
				return false;
			var leaf = witness.GetUnsafePush(1);
			var control = witness.GetUnsafePush(2);
			if (leaf.Length != ShrincsPublicKey.Size + 2 ||
				leaf[0] != ShrincsPublicKey.Size || leaf[^1] != (byte)OpcodeType.OP_CHECKSHRINCS ||
				!P2MRControlBlock.TryParse(control, out var proof) || proof.LeafVersion != TapLeafVersion.C0 ||
				!ShrincsTransactionSignature.TryParse(witness.GetUnsafePush(0), out var signature) ||
				signature.SigHash != TaprootSigHash.Default)
				return false;

			return VerifyInput(transaction, coin, ScriptVerify.Hashcover);
		}

		internal static bool VerifyInput(Transaction transaction, Coin coin, ScriptVerify scriptVerify)
		{
			var prevouts = transaction.PrecomputeTransactionData(new TxOut[] { coin.TxOut });
			var checker = new TransactionChecker(transaction, 0, coin.TxOut, prevouts);
			return new ScriptEvaluationContext { ScriptVerify = scriptVerify }
				.VerifyScript(transaction.Inputs[0].ScriptSig, coin.ScriptPubKey, checker);
		}

		internal static bool SpendsCoin(Transaction transaction, Coin coin) =>
			transaction.Inputs.Count == 1 && transaction.Inputs[0].PrevOut == coin.Outpoint &&
			transaction.Inputs[0].ScriptSig.Length == 0 &&
			transaction.Check() == TransactionCheckResult.Success &&
			transaction.TotalOut <= coin.Amount;

		private static TapScript CreateLeaf(ShrincsPublicKey publicKey) => new(
			new Script([ShrincsPublicKey.Size, .. publicKey.ToBytes(), (byte)OpcodeType.OP_CHECKSHRINCS]), TapLeafVersion.C0);
	}
}
