#if HAS_SPAN
#nullable enable
using System;
using System.Diagnostics.CodeAnalysis;
using NBitcoin.Crypto;
using NBitcoin.DataEncoders;

namespace NBitcoin
{
	/// <summary>A Hashstone tapscript P-521 signature with its optional transaction sighash byte.</summary>
	public sealed class P521TransactionSignature : ITransactionSignature
	{
		public const byte KeyVersion = 0x04;
		public const int PublicKeySize = P521PublicKey.Size;
		public const int SignatureSize = P521PublicKey.SignatureSize;
		private readonly byte[] _signature;

		private P521TransactionSignature(byte[] signature, TaprootSigHash sigHash)
		{
			_signature = signature;
			SigHash = sigHash;
		}

		public TaprootSigHash SigHash { get; }
		public int Length => _signature.Length + (SigHash == TaprootSigHash.Default ? 0 : 1);

		public static P521TransactionSignature Parse(ReadOnlySpan<byte> bytes) =>
			TryParse(bytes, out var signature) ? signature : throw new FormatException("Invalid P-521 transaction signature.");

		public static bool TryParse(ReadOnlySpan<byte> bytes, [NotNullWhen(true)] out P521TransactionSignature? result) =>
			TryParse(bytes, out result, out _);

		internal static bool TryParse(ReadOnlySpan<byte> bytes, [NotNullWhen(true)] out P521TransactionSignature? result,
			out ScriptError error)
		{
			result = null;
			error = ScriptError.P521SigSize;
			if (bytes.Length != SignatureSize && bytes.Length != SignatureSize + 1)
				return false;
			byte hashType = 0;
			if (bytes.Length == SignatureSize + 1)
			{
				hashType = bytes[SignatureSize];
				if (hashType == 0 || !TaprootExecutionData.IsValidSigHash(hashType))
				{
					error = ScriptError.P521SigHashType;
					return false;
				}
			}
			result = new P521TransactionSignature(bytes.Slice(0, SignatureSize).ToArray(), (TaprootSigHash)hashType);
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

		/// <summary>Computes the BIP342 signature hash for a P-521 check in a tapscript leaf.</summary>
		public static uint256 GetSignatureHash(Transaction transaction, PrecomputedTransactionData prevouts,
			TaprootExecutionData executionData)
		{
			if (executionData is null)
				throw new ArgumentNullException(nameof(executionData));
			return GetSignatureHash(transaction, prevouts, executionData, executionData.SigHash);
		}

		/// <summary>Signs a P-521 tapscript input.</summary>
		public static P521TransactionSignature Sign(P521PrivateKey key, Transaction transaction,
			PrecomputedTransactionData prevouts, TaprootExecutionData executionData,
			ReadOnlySpan<byte> auxiliaryRandomness = default)
		{
			if (key is null)
				throw new ArgumentNullException(nameof(key));
			if (executionData is null)
				throw new ArgumentNullException(nameof(executionData));
			var hashType = executionData.SigHash;
			Span<byte> hash = stackalloc byte[32];
			GetSignatureHash(transaction, prevouts, executionData, hashType).ToBytes(hash);
			return new P521TransactionSignature(key.Sign(hash, auxiliaryRandomness), hashType);
		}

		/// <summary>Verifies against the signature's encoded sighash using the supplied input and leaf data.</summary>
		public bool Verify(P521PublicKey key, Transaction transaction, PrecomputedTransactionData prevouts,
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
			return key.Verify(hash, _signature);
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
