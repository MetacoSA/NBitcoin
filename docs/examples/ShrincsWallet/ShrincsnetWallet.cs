#nullable enable
using System;
using System.Security.Cryptography;
using NBitcoin.Crypto;
using static NBitcoin.Examples.ShrincsWallet;

namespace NBitcoin.Examples
{
	/// <summary>Two-leaf Hashcover P2MR policy for the SHRINCSnet test signet.</summary>
	public sealed class ShrincsnetWallet
	{
		private readonly TaprootInternalPubKey schnorr;
		private readonly ShrincsPublicKey shrincs;
		private readonly byte[] schnorrLeaf;
		private readonly byte[] shrincsLeaf;
		private readonly byte[] schnorrLeafHash;
		private readonly byte[] shrincsLeafHash;

		public ShrincsnetWallet(ExtPubKey child, ShrincsPublicKey shrincs)
		{
			schnorr = child.PubKey.TaprootInternalKey;
			this.shrincs = shrincs;
			schnorrLeaf = [32, .. schnorr.ToBytes(), (byte)OpcodeType.OP_CHECKSIG];
			shrincsLeaf = [32, .. SHA256.HashData(child.ChainCode), (byte)OpcodeType.OP_DROP,
				ShrincsPublicKey.Size, .. shrincs.ToBytes(), 0xd2];
			schnorrLeafHash = TapLeaf(schnorrLeaf);
			shrincsLeafHash = TapLeaf(shrincsLeaf);

			var (left, right) = schnorrLeafHash.AsSpan().SequenceCompareTo(shrincsLeafHash) < 0
				? (schnorrLeafHash, shrincsLeafHash) : (shrincsLeafHash, schnorrLeafHash);
			byte[] root = TaggedHash("TapBranch"u8, [.. left, .. right]);
			ScriptPubKey = OutputScript(root);
			Address = Bitcoin.Instance.Shrincsnet.GetBech32Encoder(Bech32Type.TAPROOT_ADDRESS, true)!.Encode(2, root);
		}

		public Script ScriptPubKey { get; }
		public string Address { get; }

		public Transaction Spend(Coin coin, TxOut payment, Script change, FeeRate feeRate, Key signer)
		{
			if (!signer.PubKey.TaprootInternalKey.Equals(schnorr))
				throw new ArgumentException("Expected the Schnorr key for this output.", nameof(signer));
			var tx = CreateUnsigned(coin, payment, change, feeRate, 64, schnorrLeaf, shrincsLeafHash);
			tx.Inputs[0].WitScript = Witness(signer.SignTaprootScriptSpend(SchnorrMessage(tx, coin)).ToBytes(),
				schnorrLeaf, shrincsLeafHash);
			return tx;
		}

		public Transaction Spend(Coin coin, TxOut payment, Script change, FeeRate feeRate, ShrincsPrivateKey signer)
		{
			if (!signer.PubKey.Equals(shrincs))
				throw new ArgumentException("Expected the SHRINCS key for this output.", nameof(signer));
			var tx = CreateUnsigned(coin, payment, change, feeRate, ShrincsPublicKey.StatelessSignatureSize,
				shrincsLeaf, schnorrLeafHash);
			tx.Inputs[0].WitScript = Witness(signer.Sign(SignatureMessage(tx, coin, shrincsLeafHash), Context),
				shrincsLeaf, schnorrLeafHash);
			return tx;
		}

		public bool VerifySpend(Transaction tx, Coin coin)
		{
			if (coin.ScriptPubKey != ScriptPubKey || !SpendsCoin(tx, coin))
				return false;
			var witness = tx.Inputs[0].WitScript;
			if (witness.PushCount != 3)
				return false;
			var signature = witness.GetUnsafePush(0);
			var leaf = witness.GetUnsafePush(1);
			var control = witness.GetUnsafePush(2);
			if (control.Length != 33 || control[0] != 0xc1)
				return false;
			if (leaf.AsSpan().SequenceEqual(shrincsLeaf) && control.AsSpan(1).SequenceEqual(schnorrLeafHash))
				return shrincs.Verify(SignatureMessage(tx, coin, shrincsLeafHash), signature, Context);
			return leaf.AsSpan().SequenceEqual(schnorrLeaf) && control.AsSpan(1).SequenceEqual(shrincsLeafHash)
				&& signature.Length == 64 && TaprootSignature.TryParse(signature, out var parsed)
				&& schnorr.AsTaprootPubKey().VerifySignature(SchnorrMessage(tx, coin), parsed.SchnorrSignature);
		}

		private Transaction CreateUnsigned(Coin coin, TxOut payment, Script change, FeeRate feeRate,
			int signatureSize, byte[] leaf, byte[] siblingHash)
		{
			if (coin.ScriptPubKey != ScriptPubKey)
				throw new ArgumentException("The coin does not match this P2MR policy.", nameof(coin));
			if (feeRate.SatoshiPerByte <= 0m)
				throw new ArgumentOutOfRangeException(nameof(feeRate));
			return CreateSpend(Bitcoin.Instance.Shrincsnet, coin, payment, change, feeRate,
				Witness(new byte[signatureSize], leaf, siblingHash));
		}

		private uint256 SchnorrMessage(Transaction tx, Coin coin) =>
			tx.GetSignatureHashTaproot([coin.TxOut], new TaprootExecutionData(0, new uint256(schnorrLeafHash)));

		private static WitScript Witness(byte[] signature, byte[] leaf, byte[] siblingHash) =>
			new(new byte[][] { signature, leaf, [0xc1, .. siblingHash] });
	}
}
