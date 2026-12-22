#if HAS_SPAN
#nullable enable
using System;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using NBitcoin.Crypto;
using NBitcoin.DataEncoders;

namespace NBitcoin
{
	/// <summary>A Hashcover tapscript signature with its optional transaction sighash byte.</summary>
	public sealed class ShrincsTransactionSignature : ITransactionSignature
	{
		public const byte KeyVersion = 0x03;
		private static ReadOnlySpan<byte> Context => "bitcoin/tapscript"u8;
		private readonly byte[] _signature;

		private ShrincsTransactionSignature(byte[] signature, TaprootSigHash sigHash)
		{
			_signature = signature;
			SigHash = sigHash;
		}

		public TaprootSigHash SigHash { get; }
		public bool IsStateless => _signature[0] == ShrincsPublicKey.RootHeight;
		public int Length => _signature.Length + (SigHash == TaprootSigHash.Default ? 0 : 1);

		public static ShrincsTransactionSignature Parse(ReadOnlySpan<byte> bytes)
		{
			if (TryParse(bytes, out var signature))
				return signature;
			throw new FormatException("Invalid SHRINCS transaction signature.");
		}

		public static bool TryParse(ReadOnlySpan<byte> bytes, [NotNullWhen(true)] out ShrincsTransactionSignature? result)
			=> TryParse(bytes, out result, out _);

		internal static bool TryParse(ReadOnlySpan<byte> bytes, [NotNullWhen(true)] out ShrincsTransactionSignature? result,
			out ScriptError error)
		{
			result = null;
			error = ScriptError.ShrincsSigSize;
			if (bytes.IsEmpty)
				return false;

			int depth = ShrincsPublicKey.RootHeight - bytes[0];
			int length = depth == 0 ? ShrincsPublicKey.StatelessSignatureSize :
				ShrincsPublicKey.SignatureHeaderSize + ShrincsPublicKey.LeafIndexSize(depth) + ShrincsPublicKey.StatefulBodySize(depth);
			if (bytes.Length != length && bytes.Length != length + 1)
				return false;

			byte hashType = 0;
			if (bytes.Length == length + 1)
			{
				hashType = bytes[length];
				if (hashType == 0 || !TaprootExecutionData.IsValidSigHash(hashType))
				{
					error = ScriptError.ShrincsSigHashtype;
					return false;
				}
			}

			result = new ShrincsTransactionSignature(bytes.Slice(0, length).ToArray(), (TaprootSigHash)hashType);
			error = ScriptError.OK;
			return true;
		}

		public byte[] ToBytes()
		{
			byte[] bytes = new byte[Length];
			_signature.CopyTo(bytes, 0);
			if (SigHash != TaprootSigHash.Default)
				bytes[bytes.Length - 1] = (byte)SigHash;
			return bytes;
		}

		public override string ToString() => Encoders.Hex.EncodeData(ToBytes());

		/// <summary>Computes the BIP342 signature hash for a SHRINCS check in a tapscript leaf.</summary>
		public static uint256 GetSignatureHash(Transaction transaction, PrecomputedTransactionData prevouts,
			TaprootExecutionData executionData)
		{
			if (executionData is null)
				throw new ArgumentNullException(nameof(executionData));
			return GetSignatureHash(transaction, prevouts, executionData, executionData.SigHash);
		}

		/// <summary>Signs a tapscript input. Supply durable state for stateful signing.</summary>
		public static ShrincsTransactionSignature Sign(ShrincsPrivateKey key, Transaction transaction,
			PrecomputedTransactionData prevouts, TaprootExecutionData executionData,
			IShrincsState? state = null, bool randomized = false)
		{
			if (key is null)
				throw new ArgumentNullException(nameof(key));
			if (executionData is null)
				throw new ArgumentNullException(nameof(executionData));
			var hashType = executionData.SigHash;
			Span<byte> hash = stackalloc byte[32];
			GetSignatureHash(transaction, prevouts, executionData, hashType).ToBytes(hash);
			Span<byte> randomness = stackalloc byte[randomized ? ShrincsPublicKey.ElementSize : 0];
			if (randomized)
				RandomNumberGenerator.Fill(randomness);
			return new ShrincsTransactionSignature(key.Sign(hash, Context, randomness, state), hashType);
		}

		/// <summary>Verifies against the signature's encoded sighash using the supplied input and leaf data.</summary>
		public bool Verify(ShrincsPublicKey key, Transaction transaction, PrecomputedTransactionData prevouts,
			TaprootExecutionData executionData)
		{
			if (key is null)
				throw new ArgumentNullException(nameof(key));
			if (transaction is null)
				throw new ArgumentNullException(nameof(transaction));
			if (executionData is null)
				throw new ArgumentNullException(nameof(executionData));
			if (((byte)SigHash & Transaction.SIGHASH_OUTPUT_MASK) == (byte)TaprootSigHash.Single &&
				executionData.InputIndex >= transaction.Outputs.Count)
				return false;

			Span<byte> hash = stackalloc byte[32];
			GetSignatureHash(transaction, prevouts, executionData, SigHash).ToBytes(hash);
			return key.Verify(hash, _signature, Context);
		}

		private static uint256 GetSignatureHash(Transaction transaction, PrecomputedTransactionData prevouts,
			TaprootExecutionData executionData, TaprootSigHash hashType)
		{
			if (transaction is null)
				throw new ArgumentNullException(nameof(transaction));
			if (executionData.HashVersion != HashVersion.Tapscript || executionData.TapleafHash is null)
				throw new ArgumentException("Expected a tapscript leaf hash.", nameof(executionData));

			return transaction.GetSignatureHashTaproot(prevouts, new TaprootExecutionData(executionData.InputIndex, executionData.TapleafHash)
			{
				AnnexHash = executionData.AnnexHash,
				CodeseparatorPosition = executionData.CodeseparatorPosition,
				KeyVersion = KeyVersion,
				SigHash = hashType
			});
		}
	}
}
#endif
