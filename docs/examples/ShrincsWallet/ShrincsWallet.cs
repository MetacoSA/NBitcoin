#nullable enable
using System;
using System.IO;
using System.Security.Cryptography;
using NBitcoin.Crypto;
using NBitcoin.DataEncoders;

namespace NBitcoin.Examples
{
	public static class ShrincsWallet
	{
		private const byte LeafVersion = 0xc0;
		private const byte ControlByte = LeafVersion | 1;
		private const byte CheckShrincs = 0xd2;
		private const byte ShrincsKeyVersion = 0x03;
		internal static ReadOnlySpan<byte> Context => "bitcoin/tapscript"u8;

		public static Script GetReceiveScript(ShrincsPublicKey publicKey) =>
			OutputScript(TapLeaf(CreateLeaf(publicKey)));

		public static string GetReceiveAddress(ShrincsPublicKey publicKey) =>
			Encoders.Bech32("bcrt").Encode(2, TapLeaf(CreateLeaf(publicKey)));

		public static Transaction CreateSpend(Coin coin, TxOut payment, Script changeScript, FeeRate feeRate,
			int maxSignatureSize = ShrincsPublicKey.StatelessSignatureSize)
		{
			if (maxSignatureSize < 548 || maxSignatureSize > ShrincsPublicKey.StatelessSignatureSize)
				throw new ArgumentOutOfRangeException(nameof(maxSignatureSize));
			return CreateSpend(Network.RegTest, coin, payment, changeScript, feeRate,
				CreateWitness(new byte[maxSignatureSize], new byte[ShrincsPublicKey.Size + 2]));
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
			byte[] leaf = CreateLeaf(signer.PubKey);
			byte[] leafHash = TapLeaf(leaf);
			if (!SpendsCoin(signed, coin) || signed.Inputs[0].WitScript.PushCount != 0 ||
				coin.ScriptPubKey != OutputScript(leafHash))
				throw new ArgumentException("Expected an unsigned spend of this signer's single-leaf output.");

			byte[] signature = signer.Sign(SignatureMessage(signed, coin, leafHash), Context, state: state);
			signed.Inputs[0].WitScript = CreateWitness(signature, leaf);
			return signed;
		}

		public static bool VerifySpend(Transaction transaction, Coin coin)
		{
			if (!SpendsCoin(transaction, coin))
				return false;
			var witness = transaction.Inputs[0].WitScript;
			if (witness.PushCount != 3)
				return false;
			var signature = witness.GetUnsafePush(0);
			var leaf = witness.GetUnsafePush(1);
			var control = witness.GetUnsafePush(2);
			if (leaf.Length != ShrincsPublicKey.Size + 2 ||
				leaf[0] != ShrincsPublicKey.Size || leaf[^1] != CheckShrincs ||
				control.Length < 1 || control.Length > 1 + 32 * 128 ||
				(control.Length - 1) % 32 != 0 || control[0] != ControlByte)
				return false;

			var leafHash = TapLeaf(leaf);
			var merkleRoot = leafHash;
			Span<byte> branch = stackalloc byte[64];
			for (int offset = 1; offset < control.Length; offset += 32)
			{
				var sibling = control.AsSpan(offset, 32);
				bool rootFirst = merkleRoot.AsSpan().SequenceCompareTo(sibling) <= 0;
				merkleRoot.AsSpan().CopyTo(rootFirst ? branch[..32] : branch[32..]);
				sibling.CopyTo(rootFirst ? branch[32..] : branch[..32]);
				merkleRoot = TaggedHash("TapBranch"u8, branch);
			}
			if (coin.ScriptPubKey != OutputScript(merkleRoot))
				return false;

			var publicKey = new ShrincsPublicKey(leaf.AsSpan(1, ShrincsPublicKey.Size));
			return publicKey.Verify(SignatureMessage(transaction, coin, leafHash), signature, Context);
		}

		internal static bool SpendsCoin(Transaction transaction, Coin coin) =>
			transaction.Inputs.Count == 1 && transaction.Inputs[0].PrevOut == coin.Outpoint &&
			transaction.Inputs[0].ScriptSig.Length == 0 &&
			transaction.Check() == TransactionCheckResult.Success &&
			transaction.TotalOut <= coin.Amount;

		private static byte[] CreateLeaf(ShrincsPublicKey publicKey) =>
			[ShrincsPublicKey.Size, .. publicKey.ToBytes(), CheckShrincs];

		internal static byte[] TapLeaf(byte[] leaf) =>
			TaggedHash("TapLeaf"u8, [LeafVersion, (byte)leaf.Length, .. leaf]);

		internal static Script OutputScript(byte[] merkleRoot) => new([0x52, 0x20, .. merkleRoot]);

		private static WitScript CreateWitness(byte[] signature, byte[] leaf) =>
			new(new byte[][] { signature, leaf, [ControlByte] });

		internal static byte[] SignatureMessage(Transaction transaction, Coin coin, byte[] leafHash)
		{
			var hashes = transaction.PrecomputeTransactionData(new TxOut[] { coin.TxOut });
			using var stream = new MemoryStream();
			using var writer = new BinaryWriter(stream);
			writer.Write((byte)0); // Epoch
			writer.Write((byte)0); // SIGHASH_DEFAULT
			writer.Write(transaction.Version);
			writer.Write(transaction.LockTime.Value);
			writer.Write(hashes.HashPrevoutsSingle.ToBytes());
			writer.Write(hashes.HashAmountsSingle.ToBytes());
			writer.Write(hashes.HashScriptsSingle.ToBytes());
			writer.Write(hashes.HashSequenceSingle.ToBytes());
			writer.Write(hashes.HashOutputsSingle.ToBytes());
			writer.Write((byte)2); // Script path, no annex
			writer.Write(0u); // Input index
			writer.Write(leafHash);
			writer.Write(ShrincsKeyVersion);
			writer.Write(uint.MaxValue); // No OP_CODESEPARATOR
			return TaggedHash("TapSighash"u8, stream.ToArray());
		}

		internal static byte[] TaggedHash(ReadOnlySpan<byte> tag, ReadOnlySpan<byte> data)
		{
			byte[] prefix = SHA256.HashData(tag);
			return SHA256.HashData([.. prefix, .. prefix, .. data]);
		}
	}
}
