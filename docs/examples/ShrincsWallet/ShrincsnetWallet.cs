#nullable enable
using System;
using System.Security.Cryptography;
using NBitcoin.Crypto;
using static NBitcoin.Examples.ShrincsWallet;

namespace NBitcoin.Examples
{
	/// <summary>Two-leaf Hashstone P2MR policy for the SHRINCSnet test signet.</summary>
	public sealed class ShrincsnetWallet
	{
		private readonly TaprootInternalPubKey schnorr;
		private readonly ShrincsPublicKey shrincs;
		private readonly TapScript schnorrLeaf;
		private readonly TapScript shrincsLeaf;
		private readonly P2MRControlBlock schnorrControl;
		private readonly P2MRControlBlock shrincsControl;

		public ShrincsnetWallet(ExtPubKey child, ShrincsPublicKey shrincs)
		{
			schnorr = child.PubKey.TaprootInternalKey;
			this.shrincs = shrincs;
			schnorrLeaf = new TapScript(new Script([32, .. schnorr.ToBytes(), (byte)OpcodeType.OP_CHECKSIG]), TapLeafVersion.C2);
			shrincsLeaf = new TapScript(new Script([32, .. SHA256.HashData(child.ChainCode), (byte)OpcodeType.OP_DROP,
				ShrincsPublicKey.Size, .. shrincs.ToBytes(), (byte)OpcodeType.OP_CHECKSIG]), TapLeafVersion.C2);

			var output = P2MRSpendInfo.Combine(P2MRSpendInfo.FromLeaf(schnorrLeaf), P2MRSpendInfo.FromLeaf(shrincsLeaf));
			schnorrControl = output.GetControlBlock(schnorrLeaf);
			shrincsControl = output.GetControlBlock(shrincsLeaf);
			ScriptPubKey = output.ScriptPubKey;
			Address = output.GetAddress(Bitcoin.Instance.Shrincsnet).ToString();
		}

		public Script ScriptPubKey { get; }
		public string Address { get; }

		public Transaction Spend(Coin coin, TxOut payment, Script change, FeeRate feeRate, Key signer)
		{
			if (!signer.PubKey.TaprootInternalKey.Equals(schnorr))
				throw new ArgumentException("Expected the Schnorr key for this output.", nameof(signer));
			var tx = CreateUnsigned(coin, payment, change, feeRate, 64, schnorrLeaf, schnorrControl);
			var hash = tx.GetSignatureHashTaproot([coin.TxOut], new TaprootExecutionData(0, schnorrLeaf.LeafHash));
			tx.Inputs[0].WitScript = schnorrControl.CreateWitness(schnorrLeaf, [signer.SignTaprootScriptSpend(hash).ToBytes()]);
			return tx;
		}

		public Transaction Spend(Coin coin, TxOut payment, Script change, FeeRate feeRate, ShrincsPrivateKey signer)
		{
			if (!signer.PubKey.Equals(shrincs))
				throw new ArgumentException("Expected the SHRINCS key for this output.", nameof(signer));
			var tx = CreateUnsigned(coin, payment, change, feeRate, ShrincsPublicKey.StatelessSignatureSize, shrincsLeaf, shrincsControl);
			var prevouts = tx.PrecomputeTransactionData(new TxOut[] { coin.TxOut });
			var signature = ShrincsTransactionSignature.Sign(signer, tx, prevouts, new TaprootExecutionData(0, shrincsLeaf.LeafHash) { TapscriptC2 = true });
			tx.Inputs[0].WitScript = shrincsControl.CreateWitness(shrincsLeaf, [signature.ToBytes()]);
			return tx;
		}

		public bool VerifySpend(Transaction tx, Coin coin)
		{
			if (coin.ScriptPubKey != ScriptPubKey || !SpendsCoin(tx, coin))
				return false;
			var witness = tx.Inputs[0].WitScript;
			if (witness.PushCount != 3 || witness.GetUnsafePush(2).Length != 33)
				return false;
			var leaf = witness.GetUnsafePush(1).AsSpan();
			var signature = witness.GetUnsafePush(0);
			if (leaf.SequenceEqual(shrincsLeaf.Script.ToBytes()))
			{
				if (!ShrincsTransactionSignature.TryParse(signature, out var parsed) || parsed.SigHash != TaprootSigHash.Default)
					return false;
			}
			else if (!leaf.SequenceEqual(schnorrLeaf.Script.ToBytes()) || signature.Length != 64)
			{
				return false;
			}
			return VerifyInput(tx, coin, ScriptVerify.ShrincsnetHashstone);
		}

		private Transaction CreateUnsigned(Coin coin, TxOut payment, Script change, FeeRate feeRate,
			int signatureSize, TapScript leaf, P2MRControlBlock control)
		{
			if (coin.ScriptPubKey != ScriptPubKey)
				throw new ArgumentException("The coin does not match this P2MR policy.", nameof(coin));
			if (feeRate.SatoshiPerByte <= 0m)
				throw new ArgumentOutOfRangeException(nameof(feeRate));
			return CreateSpend(Bitcoin.Instance.Shrincsnet, coin, payment, change, feeRate,
				control.CreateWitness(leaf, [new byte[signatureSize]]));
		}
	}
}
