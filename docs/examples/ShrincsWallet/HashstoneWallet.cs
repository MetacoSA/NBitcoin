#nullable enable
using System;
using System.Linq;
using NBitcoin.Crypto;
using static NBitcoin.Examples.ShrincsWallet;

namespace NBitcoin.Examples
{
	/// <summary>Hashstone two-leaf P2MR policy: secp256k1 Schnorr or P-521 + SHRINCS.</summary>
	public sealed class HashstoneWallet
	{
		private readonly Network network;
		private readonly TaprootInternalPubKey schnorr;
		private readonly P521PublicKey p521;
		private readonly ShrincsPublicKey shrincs;
		private readonly TapScript schnorrLeaf;
		private readonly TapScript pqLeaf;
		private readonly P2MRSpendInfo tree;

		public HashstoneWallet(ExtPubKey child, P521PublicKey p521, ShrincsPublicKey shrincs, Network network)
			: this(child.PubKey.TaprootInternalKey, p521, shrincs, network)
		{
		}

		public HashstoneWallet(TaprootInternalPubKey schnorr, P521PublicKey p521, ShrincsPublicKey shrincs, Network network)
		{
			this.network = network ?? throw new ArgumentNullException(nameof(network));
			this.schnorr = schnorr;
			this.p521 = p521 ?? throw new ArgumentNullException(nameof(p521));
			this.shrincs = shrincs ?? throw new ArgumentNullException(nameof(shrincs));
			schnorrLeaf = new TapScript(new Script([32, .. schnorr.ToBytes(), (byte)OpcodeType.OP_CHECKSIG]), TapLeafVersion.C2);
			pqLeaf = new TapScript(new Script([
				P521PublicKey.Size, .. p521.ToBytes(), (byte)OpcodeType.OP_CHECKSIGVERIFY,
				ShrincsPublicKey.Size, .. shrincs.ToBytes(), (byte)OpcodeType.OP_CHECKSIG]), TapLeafVersion.C2);
			tree = P2MRSpendInfo.Combine(P2MRSpendInfo.FromLeaf(schnorrLeaf), P2MRSpendInfo.FromLeaf(pqLeaf));
			ScriptPubKey = tree.ScriptPubKey;
			Address = tree.GetAddress(network).ToString();
		}

		public Script ScriptPubKey { get; }
		public string Address { get; }
		public TapScript SchnorrLeaf => schnorrLeaf;
		public TapScript HybridLeaf => pqLeaf;

		public Transaction Spend(Coin coin, TxOut payment, Script change, FeeRate feeRate, Key signer)
		{
			if (signer is null)
				throw new ArgumentNullException(nameof(signer));
			if (!signer.PubKey.TaprootInternalKey.Equals(schnorr))
				throw new ArgumentException("Expected the Schnorr key for this output.", nameof(signer));
			var tx = CreateUnsigned(coin, payment, change, feeRate, 64, schnorrLeaf);
			var hash = tx.GetSignatureHashTaproot([coin.TxOut], new TaprootExecutionData(0, schnorrLeaf.LeafHash));
			tx.Inputs[0].WitScript = tree.GetControlBlock(schnorrLeaf).CreateWitness(schnorrLeaf,
				[signer.SignTaprootScriptSpend(hash).ToBytes()]);
			return tx;
		}

		public Transaction Spend(Coin coin, TxOut payment, Script change, FeeRate feeRate,
			P521PrivateKey p521Signer, ShrincsPrivateKey shrincsSigner)
		{
			if (p521Signer is null)
				throw new ArgumentNullException(nameof(p521Signer));
			if (shrincsSigner is null)
				throw new ArgumentNullException(nameof(shrincsSigner));
			if (!p521Signer.PubKey.Equals(p521))
				throw new ArgumentException("Expected the P-521 key for this output.", nameof(p521Signer));
			if (!shrincsSigner.PubKey.Equals(shrincs))
				throw new ArgumentException("Expected the SHRINCS key for this output.", nameof(shrincsSigner));
			var tx = CreateUnsigned(coin, payment, change, feeRate,
				P521PublicKey.SignatureSize + ShrincsPublicKey.StatelessSignatureSize, pqLeaf,
				[ShrincsPublicKey.StatelessSignatureSize, P521PublicKey.SignatureSize]);
			var prevouts = tx.PrecomputeTransactionData(new TxOut[] { coin.TxOut });
			var execution = new TaprootExecutionData(0, pqLeaf.LeafHash) { TapscriptC2 = true };
			var p521Signature = P521TransactionSignature.Sign(p521Signer, tx, prevouts, execution);
			var shrincsSignature = ShrincsTransactionSignature.Sign(shrincsSigner, tx, prevouts, execution);
			tx.Inputs[0].WitScript = tree.GetControlBlock(pqLeaf).CreateWitness(pqLeaf,
				[shrincsSignature.ToBytes(), p521Signature.ToBytes()]);
			return tx;
		}

		public bool VerifySpend(Transaction transaction, Coin coin)
		{
			if (transaction is null)
				throw new ArgumentNullException(nameof(transaction));
			if (coin.ScriptPubKey != ScriptPubKey || !SpendsCoin(transaction, coin))
				return false;
			var witness = transaction.Inputs[0].WitScript;
			if (witness.PushCount < 3)
				return false;
			var control = witness.GetUnsafePush(witness.PushCount - 1);
			var leaf = witness.GetUnsafePush(witness.PushCount - 2);
			if (control.Length != 33 || control[0] != 0xc3)
				return false;
			if (leaf.AsSpan().SequenceEqual(schnorrLeaf.Script.ToBytes()))
			{
				if (witness.PushCount != 3 || witness.GetUnsafePush(0).Length != 64)
					return false;
			}
			else if (leaf.AsSpan().SequenceEqual(pqLeaf.Script.ToBytes()))
			{
				if (witness.PushCount != 4 ||
					!ShrincsTransactionSignature.TryParse(witness.GetUnsafePush(0), out var shrincsSignature) ||
					!P521TransactionSignature.TryParse(witness.GetUnsafePush(1), out var p521Signature) ||
					shrincsSignature.SigHash != TaprootSigHash.Default ||
					p521Signature.SigHash != TaprootSigHash.Default)
					return false;
			}
			else
			{
				return false;
			}
			return VerifyInput(transaction, coin, ScriptVerify.ShrincsnetHashstone);
		}

		private Transaction CreateUnsigned(Coin coin, TxOut payment, Script change, FeeRate feeRate,
			int argumentBytes, TapScript leaf, int[]? separateSizes = null)
		{
			if (coin.ScriptPubKey != ScriptPubKey)
				throw new ArgumentException("The coin does not match this P2MR policy.", nameof(coin));
			if (feeRate.SatoshiPerByte <= 0m)
				throw new ArgumentOutOfRangeException(nameof(feeRate));
			byte[][] arguments = separateSizes is null
				? [new byte[argumentBytes]]
				: separateSizes.Select(size => new byte[size]).ToArray();
			return CreateSpend(network, coin, payment, change, feeRate,
				tree.GetControlBlock(leaf).CreateWitness(leaf, arguments));
		}
	}
}
