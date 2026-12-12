#nullable enable
using System;
using System.Security.Cryptography;
using NBitcoin.Crypto;
using NBitcoin.DataEncoders;
using static NBitcoin.Examples.ShrincsWallet;

namespace NBitcoin.Examples
{
	/// <summary>Two-leaf Hashcover P2MR policy for the SHRINCSnet test signet.</summary>
	public sealed class ShrincsnetWallet
	{
		public const string SignetChallenge = "512103e315631984f5d5cbe7e95fe0cf05e9807e90a951c63fa4c01935e59286fb612551ae";
		public const uint NetworkMagic = 0x984eae2d;
		public const string GenesisHash = "00000008819873e925422c1ff0f99f7cc9bbb232af63a077a480a3633bee1ef6";
		public const int HashcoverActivationHeight = 1850;
		public const string ActivationBlockHash = "0000017290092a4e4828d1831cbe749c56fb938e8c1fb87e784825f31a91bf3f";
		public const string ExplorerApi = "https://mempool.shrincsnet.com/api";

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
			Address = Encoders.Bech32("tb").Encode(2, root);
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
			return CreateSpend(Network.TestNet, coin, payment, change, feeRate,
				Witness(new byte[signatureSize], leaf, siblingHash));
		}

		private uint256 SchnorrMessage(Transaction tx, Coin coin) =>
			tx.GetSignatureHashTaproot([coin.TxOut], new TaprootExecutionData(0, new uint256(schnorrLeafHash)));

		private static WitScript Witness(byte[] signature, byte[] leaf, byte[] siblingHash) =>
			new(new byte[][] { signature, leaf, [0xc1, .. siblingHash] });
	}
}
